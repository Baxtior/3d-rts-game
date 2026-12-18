using System.Collections.Generic;
using LineOfFire.Combat;
using LineOfFire.Containers;
using LineOfFire.Core;
using LineOfFire.Visibility;
using UnityEngine;

namespace LineOfFire.Units
{
    /// <summary>
    /// "Мозг" бойца: то, что он делает сам, без приказов игрока.
    /// - Дойдя до точки приказа, занимает ближайшее укрытие, повёрнутое к угрозе.
    /// - Под огнём вне укрытия ищет укрытие рядом.
    /// - Если укрытие перестало защищать от угрозы (враг зашёл с фланга), меняет его.
    /// - Медик сам идёт к ближайшему раненому своей стороны и поднимает его.
    /// Техника укрытия не ищет.
    /// </summary>
    [RequireComponent(typeof(Unit))]
    public class UnitBrain : MonoBehaviour
    {
        public enum Activity
        {
            Idle,
            MovingByOrder,
            MovingToCover,
            InCover,
            GoingToPatient,
            Treating,
            Entering,
            Digging,
            Dodging
        }

        const float ThinkInterval = 0.5f;
        const float RecheckCoverInterval = 2f;
        const float FailedSearchCooldown = 3f;
        const float OrderCoverRadius = 6f;
        const float IdleCoverRadius = 5f;
        const float UnderFireCoverRadius = 10f;
        const float AttackCoverRadius = 4f;
        const float MedicSearchRadius = 60f;
        const float TreatDistance = 1.6f;
        const float TreatSeconds = 5f;
        const float ReviveHealth = 35f;
        const float AssumedThreatDistance = 50f;
        /// <summary>Дальше этого от точки укрытия — значит, до неё не дошли или нас оттолкнули.</summary>
        const float CoverTolerance = 1.5f;
        /// <summary>Сколько раз возвращаться в укрытие, если нас из него вытолкнули.</summary>
        const int MaxCoverReturns = 2;
        /// <summary>Недоступную точку укрытия боец не выбирает столько секунд.</summary>
        const float BadCoverMemory = 30f;
        // Уход из-под техники.
        const float DodgeCheckInterval = 0.2f;
        const float DodgeLookAhead = 2.5f;   // на сколько секунд вперёд смотрим на путь машины
        const float DodgeMaxTime = 3f;

        // Какой медик к какому раненому идёт: чтобы двое не бежали к одному.
        static readonly Dictionary<int, int> patientToMedic = new Dictionary<int, int>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => patientToMedic.Clear();

        Unit self;
        CoverPoint cover;
        Activity activity = Activity.Idle;
        Vector3 orderDestination;
        Vector3 orderFacing = Vector3.forward;
        Vector3 defaultFacing;
        float thinkTimer;
        float recheckTimer;
        float searchCooldown;

        Unit patient;
        float treatTimer;

        UnitContainer enterTarget;
        float enterRepathTimer;

        // Защита от «метаний»: время в пути к укрытию, возвраты в него и точки, до которых не дойти.
        float coverMoveTime;
        float coverMoveLimit;
        int coverReturns;
        readonly Dictionary<CoverPoint, float> badCover = new Dictionary<CoverPoint, float>();

        /// <summary>Когда последний раз по бойцу стреляли или прижимали огнём.</summary>
        float lastDangerTime = -100f;
        const float DangerMemory = 4f;

        // Тактика (этап 2): позиция, которую боец держит, отход, смена позиции, перебежки.
        const float TacticalInterval = 1f;
        /// <summary>Без приказа боец не уходит от своей позиции дальше этого (кроме отхода).</summary>
        const float PostLeash = 25f;
        const float RetreatCooldown = 12f;
        const float RepositionCooldown = 6f;
        const float BoundStep = 14f;
        Vector3 post;
        float tacticalTimer;
        float retreatCooldown;
        float repositionCooldown;
        float boundWait;
        bool retreating;
        bool bounding;

        float dodgeCheckTimer;
        float dodgeTime;
        Activity activityBeforeDodge;

        public Activity CurrentActivity => activity;
        public bool InCover => activity == Activity.InCover;
        /// <summary>Перебегает к следующему укрытию при сближении с целью.</summary>
        public bool IsBounding => bounding && (activity == Activity.MovingToCover || activity == Activity.MovingByOrder);
        /// <summary>Лежит в укрытии и прикрывает огнём перебегающих товарищей.</summary>
        public bool IsOverwatching
        {
            get
            {
                if (activity != Activity.InCover) return false;
                Squad squad = Squad.Of(self);
                return squad != null && squad.AnyBounding(self);
            }
        }
        public CoverPoint Cover => cover;
        public Unit Patient => patient;
        public float TreatProgress => activity == Activity.Treating ? 1f - treatTimer / TreatSeconds : 0f;

        void Awake()
        {
            self = GetComponent<Unit>();
            // Разносим "размышления" разных бойцов по кадрам.
            thinkTimer = SimRandom.Value() * ThinkInterval;
        }

        void Start()
        {
            defaultFacing = transform.forward;
            post = transform.position;
            if (self.IsInfantry) self.Combat.BrainHandlesApproach = true;
        }

        void OnDisable()
        {
            ReleaseCover();
            ReleasePatient();
        }

        // ---------- Приказы игрока ----------

        /// <summary>Приказ двигаться: идём в точку, по прибытии займём укрытие рядом.</summary>
        public void OnMoveOrder(Vector3 destination, Vector3 facing)
        {
            // Сидит в здании или машине — сначала выходит в сторону цели.
            if (self.IsInside) self.Container.Exit(self, destination);
            enterTarget = null;
            ReleaseCover();
            ReleasePatient();
            orderDestination = destination;
            post = destination;
            facing.y = 0f;
            if (facing.sqrMagnitude > 0.01f) orderFacing = facing.normalized;
            defaultFacing = orderFacing;
            searchCooldown = 0f;

            if (self.MoveTo(destination)) activity = Activity.MovingByOrder;
            else activity = Activity.Idle;
        }

        /// <summary>Приказ занять здание или сесть в машину.</summary>
        public void OnEnterOrder(UnitContainer target)
        {
            if (target == null || !self.IsInfantry) return;
            if (self.Container == target) return;
            if (self.IsInside) self.Container.Exit(self, target.transform.position);
            ReleaseCover();
            ReleasePatient();
            self.Combat.ClearOrders();
            enterTarget = target;
            enterRepathTimer = 0f;
            activity = Activity.Entering;
        }

        /// <summary>Приказ инженеру: идти к окопу и рыть его, пока не будет готов.</summary>
        public void OnDigOrder(global::LineOfFire.Fortifications.Fortification target)
        {
            if (target == null || !self.Definition.isEngineer || target.IsComplete) return;
            if (self.IsInside) self.Container.Exit(self, target.Position);
            ReleaseCover();
            ReleasePatient();
            self.Combat.ClearOrders();
            digTarget = target;
            digRepathTimer = 0f;
            activity = Activity.Digging;
        }

        global::LineOfFire.Fortifications.Fortification digTarget;
        float digRepathTimer;

        /// <summary>Окоп, который сейчас роет инженер (для интерфейса).</summary>
        public global::LineOfFire.Fortifications.Fortification DigTarget =>
            activity == Activity.Digging ? digTarget : null;

        void UpdateDigging(float dt)
        {
            if (digTarget == null || digTarget.IsComplete)
            {
                // Окоп готов — инженер в нём и остаётся, как в укрытии.
                digTarget = null;
                activity = Activity.Idle;
                thinkTimer = 0f;
                return;
            }

            Vector3 work = digTarget.WorkPoint(transform.position);
            Vector3 d = work - transform.position;
            d.y = 0f;
            if (d.magnitude <= 1.6f)
            {
                self.Stop();
                digTarget.AddWork(dt * self.Definition.workRate);
                return;
            }

            digRepathTimer -= dt;
            if (digRepathTimer > 0f) return;
            digRepathTimer = 1f;
            if (!self.MoveTo(work))
            {
                digTarget = null;
                activity = Activity.Idle;
            }
        }

        /// <summary>Приказ атаковать: сближением занимается UnitCombat, мозг только отпускает укрытие.</summary>
        public void OnAttackOrder()
        {
            ReleasePatient();
            ReleaseCover();
            searchCooldown = 0f;
            activity = Activity.Idle;
        }

        // ---------- Основной цикл ----------

        void Update()
        {
            // Постройки не ходят и не ищут укрытий. На клиенте сетевой игры решения принимает хост.
            if (self.IsStructure || !global::LineOfFire.Network.NetSession.IsSimulating) return;
            if (!self.IsAlive)
            {
                ReleaseCover();
                ReleasePatient();
                activity = Activity.Idle;
                return;
            }

            float dt = Time.deltaTime;
            searchCooldown -= dt;
            retreatCooldown -= dt;
            repositionCooldown -= dt;
            boundWait -= dt;

            // В здании или машине: укрытия не ищем, стрельбой занимается UnitCombat.
            if (self.IsInside)
            {
                ReleaseCover();
                if (activity != Activity.Idle) activity = Activity.Idle;
                return;
            }

            if (self.IsInfantry) UpdateStance();

            if (self.IsInfantry)
            {
                if (activity == Activity.Dodging)
                {
                    UpdateDodge(dt);
                    return;
                }
                dodgeCheckTimer -= dt;
                if (dodgeCheckTimer <= 0f)
                {
                    dodgeCheckTimer = DodgeCheckInterval;
                    if (TryDodgeVehicle()) return;
                }
            }

            if (activity == Activity.Entering)
            {
                UpdateEntering(dt);
                return;
            }

            if (activity == Activity.Digging)
            {
                UpdateDigging(dt);
                return;
            }

            if (self.Definition.isMedic && UpdateMedic(dt)) return;
            if (!self.IsInfantry)
            {
                // Техника и постройки укрытий не ищут; технике нужно только понять, что приказ выполнен.
                if (activity == Activity.MovingByOrder && self.HasArrived) activity = Activity.Idle;
                return;
            }

            switch (activity)
            {
                case Activity.MovingByOrder:
                    if (self.HasArrived)
                    {
                        bounding = false;
                        activity = Activity.Idle;
                        TrySeekCover(orderDestination, OrderCoverRadius);
                    }
                    return;

                case Activity.MovingToCover:
                    if (cover == null) { activity = Activity.Idle; return; }
                    coverMoveTime += dt;
                    if (self.HasArrived)
                    {
                        // Дошли, но не туда: точка за препятствием или вне навигационной сетки.
                        if ((transform.position - cover.Position).sqrMagnitude > CoverTolerance * CoverTolerance * 4f)
                        {
                            GiveUpCover();
                            return;
                        }
                        activity = Activity.InCover;
                        recheckTimer = RecheckCoverInterval;
                        // После перебежки — пару секунд огня из нового укрытия, потом дальше.
                        if (bounding) boundWait = 1.5f + SimRandom.Value() * 1.5f;
                        bounding = false;
                        retreating = false;
                    }
                    else if (coverMoveTime > coverMoveLimit)
                    {
                        // Застряли по дороге (затолкали, путь перекрыт) — эту точку бросаем.
                        GiveUpCover();
                    }
                    return;

                case Activity.InCover:
                    if (cover == null)
                    {
                        activity = Activity.Idle;
                        return;
                    }
                    // Нас вытолкнули из укрытия (проезжала техника, толкались свои) — пару раз возвращаемся,
                    // потом ищем другое место, а не бегаем туда-сюда.
                    if ((transform.position - cover.Position).sqrMagnitude > 2.5f * 2.5f)
                    {
                        if (coverReturns < MaxCoverReturns && self.MoveTo(cover.Position))
                        {
                            coverReturns++;
                            StartCoverMove(cover.Position);
                        }
                        else
                        {
                            GiveUpCover();
                        }
                        return;
                    }
                    if (TacticalUpdate(dt)) return;
                    recheckTimer -= dt;
                    if (recheckTimer <= 0f)
                    {
                        recheckTimer = RecheckCoverInterval;
                        RecheckCover();
                    }
                    if (!self.IsMoving) FaceThreat(dt);
                    return;
            }

            // Idle: думаем раз в полсекунды.
            thinkTimer -= dt;
            if (thinkTimer > 0f) return;
            thinkTimer = ThinkInterval;

            // Сближается с целью по приказу атаки (техника) — не мешаем.
            if (self.Combat.IsChasing) return;
            if (self.IsInfantry)
            {
                tacticalTimer = 0f; // в Idle решаем сразу
                if (TacticalUpdate(dt)) return;
            }

            bool underFire = Time.time - self.LastAttackedTime < 3f || self.Suppression > 10f;
            float radius = self.Combat.ForcedTarget != null ? AttackCoverRadius
                         : underFire ? UnderFireCoverRadius : IdleCoverRadius;
            TrySeekCover(transform.position, radius);
        }

        // ---------- Тактика ----------

        /// <summary>
        /// Решения бойца без приказа игрока (раз в секунду). Возвращает true, если боец начал что-то делать.
        /// По приказу атаки — сближение перебежками. Иначе: отход, если ранен, прижат в чистом поле
        /// или врагов втрое больше; смена укрытия, если из своего не достать ни одного врага.
        /// </summary>
        bool TacticalUpdate(float dt)
        {
            tacticalTimer -= dt;
            if (tacticalTimer > 0f) return false;
            tacticalTimer = TacticalInterval * (0.8f + 0.4f * SimRandom.Value());

            Unit forced = self.Combat.ForcedTarget;
            if (forced != null) return UpdateBounding(forced);

            Unit enemy = NearestVisibleEnemy(out float enemyDistance);
            if (enemy == null) return false;
            bool danger = Time.time - lastDangerTime < DangerMemory;

            // 1. Отход.
            if (danger && retreatCooldown <= 0f)
            {
                bool hurt = self.Health < self.MaxHealth * 0.35f;
                int enemies = CountVisibleEnemies(40f);
                int friends = CountFriends(25f);
                bool overwhelmed = enemies >= 3 && enemies >= (friends + 1) * 3;
                float protection = CoverObject.GetProtection(transform.position, enemy.EyePosition);
                bool pinnedInOpen = self.SuppressionState != SuppressionState.Normal && protection < 0.15f;
                if ((hurt || overwhelmed || pinnedInOpen) && TryRetreat(enemy)) return true;
            }

            // 2. Смена позиции: враг рядом, а стрелять не в кого (укрытие «слепое» или враг за домом).
            float range = self.Definition.weapon.range;
            if (self.Combat.CurrentTarget == null && enemyDistance < range + 15f && repositionCooldown <= 0f &&
                self.SuppressionState != SuppressionState.Suppressed)
            {
                repositionCooldown = RepositionCooldown;
                CleanBadCover();
                CoverPoint best = CoverPoints.FindBest(self, transform.position, 12f, enemy.EyePosition, enemy,
                    p => badCover.ContainsKey(p) || (p.Position - post).sqrMagnitude > PostLeash * PostLeash);
                if (best != null && best != cover) return OccupyCover(best);
            }
            return false;
        }

        /// <summary>Отход: укрытие в 10–30 м в сторону от врага. Туда же переносится позиция бойца.</summary>
        bool TryRetreat(Unit enemy)
        {
            retreatCooldown = RetreatCooldown;
            Vector3 away = transform.position - enemy.transform.position;
            away.y = 0f;
            if (away.sqrMagnitude < 0.01f) return false;
            away.Normalize();
            CleanBadCover();
            Vector3 pos = transform.position;
            CoverPoint best = CoverPoints.FindBest(self, pos + away * 18f, 14f, enemy.EyePosition, null,
                p => badCover.ContainsKey(p) || (p.Position - pos).sqrMagnitude < 8f * 8f);
            if (best == null) return false;
            post = best.Position;
            if (!OccupyCover(best)) return false;
            retreating = true;
            return true;
        }

        /// <summary>
        /// Сближение по приказу атаки: перебежка к укрытию, которое ближе к цели хотя бы на 5 м;
        /// после перебежки — пауза с огнём. Нет укрытий — короткий рывок пригнувшись прямо к цели.
        /// Как только цель можно обстреливать — боец занимает укрытие рядом и стреляет.
        /// </summary>
        bool UpdateBounding(Unit target)
        {
            if (boundWait > 0f) return false;
            // Перебежки по очереди: пока бежит другая огневая группа, эта прикрывает.
            Squad squad = Squad.Of(self);
            if (squad != null && squad.OtherTeamBounding(self) && self.Combat.CurrentTarget != target) return false;
            Vector3 pos = transform.position;
            Vector3 tp = target.transform.position;
            Vector3 toward = tp - pos;
            toward.y = 0f;
            float d = toward.magnitude;
            if (d < 0.1f) return false;
            toward /= d;

            if (self.Combat.CurrentTarget == target)
            {
                // Уже стреляем по цели: если не в укрытии — найти укрытие рядом, не теряя её из виду.
                if (activity == Activity.InCover) return false;
                TrySeekCover(pos, AttackCoverRadius);
                return activity != Activity.Idle;
            }

            float minDistance = d - 5f;
            CleanBadCover();
            CoverPoint best = CoverPoints.FindBest(self, pos + toward * BoundStep, BoundStep * 0.7f, target.EyePosition, null,
                p => badCover.ContainsKey(p) || (p.Position - tp).sqrMagnitude > minDistance * minDistance);
            if (best != null && best != cover)
            {
                if (!OccupyCover(best)) return false;
                bounding = true;
                post = best.Position;
                return true;
            }

            // Укрытий по пути нет — рывок на несколько метров, дальше снова ищем.
            ReleaseCover();
            float step = Mathf.Min(BoundStep * 0.7f, Mathf.Max(3f, d - self.Definition.weapon.range * 0.8f));
            orderDestination = pos + toward * step;
            if (!self.MoveTo(orderDestination)) return false;
            activity = Activity.MovingByOrder;
            bounding = true;
            post = orderDestination;
            boundWait = 1f;
            return true;
        }

        bool OccupyCover(CoverPoint point)
        {
            ReleaseCover();
            CoverPoints.Reserve(point, self);
            cover = point;
            coverReturns = 0;
            if (!self.MoveTo(point.Position))
            {
                GiveUpCover();
                return false;
            }
            StartCoverMove(point.Position);
            return true;
        }

        Unit NearestVisibleEnemy(out float distance)
        {
            Unit nearest = null;
            float best = 150f * 150f;
            foreach (Unit u in Unit.All)
            {
                if (!self.IsEnemyOf(u) || !u.IsAlive || !u.Definition.HasWeapon || u.IsDrone) continue;
                float d = (u.transform.position - transform.position).sqrMagnitude;
                if (d >= best) continue;
                if (!VisibilitySystem.IsVisibleTo(self.OwnerId, u)) continue;
                best = d;
                nearest = u;
            }
            distance = nearest != null ? Mathf.Sqrt(best) : float.MaxValue;
            return nearest;
        }

        int CountVisibleEnemies(float radius)
        {
            int n = 0;
            float r2 = radius * radius;
            foreach (Unit u in Unit.All)
            {
                if (!self.IsEnemyOf(u) || !u.IsAlive || !u.Definition.HasWeapon || u.IsDrone) continue;
                if ((u.transform.position - transform.position).sqrMagnitude > r2) continue;
                if (!VisibilitySystem.IsVisibleTo(self.OwnerId, u)) continue;
                // Техника стоит нескольких бойцов.
                n += u.Definition.isVehicle ? 3 : 1;
            }
            return n;
        }

        int CountFriends(float radius)
        {
            int n = 0;
            float r2 = radius * radius;
            foreach (Unit u in Unit.All)
            {
                if (u == self || u.OwnerId != self.OwnerId || !u.IsAlive || !u.Definition.HasWeapon || u.IsStructure) continue;
                if ((u.transform.position - transform.position).sqrMagnitude > r2) continue;
                n += u.Definition.isVehicle ? 3 : 1;
            }
            return n;
        }

        // ---------- Стойка ----------

        /// <summary>
        /// Как боец держится: в укрытии — пригнувшись; под огнём в чистом поле — ложится;
        /// перебегает под огнём пригнувшись; когда стрельба стихла — встаёт.
        /// </summary>
        void UpdateStance()
        {
            if (Time.time - self.LastAttackedTime < 3f || self.Suppression > 10f) lastDangerTime = Time.time;
            bool danger = Time.time - lastDangerTime < DangerMemory;

            Stance want;
            switch (activity)
            {
                case Activity.InCover:
                    want = Stance.Crouch;
                    break;
                case Activity.Dodging:
                    want = Stance.Stand; // из-под машины — бегом
                    break;
                case Activity.MovingToCover when retreating:
                    want = Stance.Stand; // отходит бегом
                    break;
                case Activity.MovingByOrder:
                case Activity.MovingToCover:
                case Activity.Entering:
                case Activity.GoingToPatient:
                    want = danger ? Stance.Crouch : Stance.Stand;
                    break;
                case Activity.Digging:
                case Activity.Treating:
                    want = danger ? Stance.Crouch : Stance.Stand;
                    break;
                default:
                    // Стоит без укрытия: под огнём — на землю, пока не найдёт, куда переползти.
                    want = danger && !self.Combat.IsChasing ? Stance.Prone : Stance.Stand;
                    break;
            }
            self.Stance = want;
        }

        // ---------- Уход из-под техники ----------

        /// <summary>
        /// Смотрим на едущую технику рядом (и чужую, и свою): если её путь на ближайшие секунды
        /// проходит через бойца — отскакиваем в сторону, поперёк её движения.
        /// Прижатый огнём боец реагирует хуже: иногда не успевает.
        /// </summary>
        bool TryDodgeVehicle()
        {
            Vector3 pos = transform.position;
            foreach (Unit v in Unit.All)
            {
                if (!v.Definition.isVehicle || v.IsDead || v.Agent == null || !v.Agent.enabled) continue;
                Vector3 vel = v.Agent.velocity;
                vel.y = 0f;
                float speed = vel.magnitude;
                if (speed < 1.2f) continue;
                Vector3 rel = pos - v.transform.position;
                rel.y = 0f;
                float reach = speed * DodgeLookAhead + v.Definition.bodySize.z / 2f;
                if (rel.sqrMagnitude > reach * reach) continue;

                Vector3 dir = vel / speed;
                float ahead = Vector3.Dot(rel, dir);
                if (ahead < -v.Definition.bodySize.z / 2f) continue; // машина уже проехала
                Vector3 side = Vector3.Cross(Vector3.up, dir);
                float lateral = Vector3.Dot(rel, side);
                float danger = v.Definition.bodySize.x / 2f + 1.5f;
                if (Mathf.Abs(lateral) > danger) continue;

                if (self.SuppressionState == SuppressionState.Suppressed && !SimRandom.Chance(0.4f)) return false;
                if (self.SuppressionState == SuppressionState.Pinned && !SimRandom.Chance(0.75f)) return false;

                // Отскок в ту сторону, где боец уже стоит относительно оси машины.
                float sign = lateral >= 0f ? 1f : -1f;
                Vector3 target = pos + side * sign * (danger + 2.5f - Mathf.Abs(lateral)) + dir * 1f;
                if (!self.MoveTo(target))
                {
                    // В эту сторону некуда — пробуем в другую.
                    target = pos - side * sign * (danger + 2.5f + Mathf.Abs(lateral));
                    if (!self.MoveTo(target)) return false;
                }
                if (activity != Activity.Dodging) activityBeforeDodge = activity;
                if (activity == Activity.InCover || activity == Activity.MovingToCover) ReleaseCover();
                activity = Activity.Dodging;
                dodgeTime = 0f;
                return true;
            }
            return false;
        }

        void UpdateDodge(float dt)
        {
            dodgeTime += dt;
            if (!self.HasArrived && dodgeTime < DodgeMaxTime) return;

            // Отскочили — возвращаемся к тому, чем были заняты.
            switch (activityBeforeDodge)
            {
                case Activity.MovingByOrder:
                    activity = self.MoveTo(orderDestination) ? Activity.MovingByOrder : Activity.Idle;
                    break;
                case Activity.Entering:
                    activity = enterTarget != null ? Activity.Entering : Activity.Idle;
                    enterRepathTimer = 0f;
                    break;
                case Activity.Digging:
                    activity = digTarget != null ? Activity.Digging : Activity.Idle;
                    digRepathTimer = 0f;
                    break;
                case Activity.GoingToPatient:
                case Activity.Treating:
                    ReleasePatient();
                    activity = Activity.Idle;
                    break;
                default:
                    activity = Activity.Idle;
                    searchCooldown = 0f; // сразу ищем укрытие на новом месте
                    break;
            }
            // Сразу проверяем снова: машина может ехать дальше на нас.
            dodgeCheckTimer = 0f;
        }

        // ---------- Вход в здание / машину ----------

        void UpdateEntering(float dt)
        {
            if (enterTarget == null || !enterTarget.CanEnter(self))
            {
                // Здание занято врагом, мест нет или машина уничтожена.
                enterTarget = null;
                activity = Activity.Idle;
                return;
            }

            if (enterTarget.DistanceTo(transform.position) <= enterTarget.EnterDistance)
            {
                enterTarget.TryEnter(self);
                enterTarget = null;
                activity = Activity.Idle;
                return;
            }

            // Машина может ехать — периодически пересчитываем путь к ней.
            enterRepathTimer -= dt;
            if (enterRepathTimer <= 0f)
            {
                enterRepathTimer = 0.5f;
                self.MoveTo(enterTarget.EntrancePoint(transform.position));
            }
        }

        // ---------- Укрытия ----------

        void TrySeekCover(Vector3 around, float radius)
        {
            if (searchCooldown > 0f) return;

            Vector3 threat = ThreatPosition();
            Unit mustSee = self.Combat.ForcedTarget;
            CleanBadCover();
            Squad squad = Squad.Of(self);
            // Не вплотную к товарищам: одна граната или очередь не должна накрыть двоих.
            CoverPoint best = CoverPoints.FindBest(self, around, radius, threat, mustSee,
                p => badCover.ContainsKey(p) || (squad != null && squad.IsNearMemberCover(p.Position, self, 2.5f)));
            if (best == null)
            {
                searchCooldown = FailedSearchCooldown;
                return;
            }

            CoverPoints.Reserve(best, self);
            cover = best;
            coverReturns = 0;
            if ((transform.position - best.Position).sqrMagnitude < 0.5f * 0.5f)
            {
                activity = Activity.InCover;
                recheckTimer = RecheckCoverInterval;
            }
            else if (self.MoveTo(best.Position))
            {
                StartCoverMove(best.Position);
            }
            else
            {
                GiveUpCover();
            }
        }

        void StartCoverMove(Vector3 target)
        {
            activity = Activity.MovingToCover;
            coverMoveTime = 0f;
            // Запас по времени: вдвое дольше, чем идти по прямой, плюс 4 с на толкотню.
            float distance = Vector3.Distance(transform.position, target);
            coverMoveLimit = 4f + 2f * distance / Mathf.Max(1f, self.Definition.speed);
        }

        /// <summary>До укрытия не добраться: запоминаем точку как плохую и какое-то время стоим на месте.</summary>
        void GiveUpCover()
        {
            if (cover != null) badCover[cover] = Time.time + BadCoverMemory;
            ReleaseCover();
            self.Stop();
            activity = Activity.Idle;
            searchCooldown = FailedSearchCooldown * 2f;
        }

        static readonly List<CoverPoint> expired = new List<CoverPoint>();

        void CleanBadCover()
        {
            if (badCover.Count == 0) return;
            expired.Clear();
            foreach (var kv in badCover)
                if (Time.time >= kv.Value) expired.Add(kv.Key);
            foreach (CoverPoint p in expired) badCover.Remove(p);
        }

        void RecheckCover()
        {
            float protection = CoverObject.GetProtection(cover.Position, ThreatPosition());
            // Укрытие больше не прикрывает от угрозы, и по нам стреляют — меняем позицию.
            if (protection < 0.15f && self.Suppression > 15f)
            {
                ReleaseCover();
                activity = Activity.Idle;
                searchCooldown = 0f;
                TrySeekCover(transform.position, UnderFireCoverRadius);
            }
        }

        void ReleaseCover()
        {
            if (cover == null) return;
            CoverPoints.Release(self);
            cover = null;
        }

        /// <summary>
        /// Откуда ждать огня: ближайший видимый враг; иначе тот, кто стрелял недавно;
        /// иначе — по направлению последнего приказа.
        /// </summary>
        Vector3 ThreatPosition()
        {
            Unit nearest = null;
            float best = 120f * 120f;
            foreach (Unit u in Unit.All)
            {
                if (!self.IsEnemyOf(u) || !u.IsAlive || !u.Definition.HasWeapon) continue;
                if (!VisibilitySystem.IsVisibleTo(self.OwnerId, u)) continue;
                float d = (u.transform.position - transform.position).sqrMagnitude;
                if (d < best)
                {
                    best = d;
                    nearest = u;
                }
            }
            if (nearest != null) return nearest.EyePosition;

            Unit attacker = self.LastAttacker;
            if (attacker != null && Time.time - self.LastAttackedTime < 10f) return attacker.EyePosition;

            return transform.position + defaultFacing * AssumedThreatDistance + Vector3.up * 1.6f;
        }

        void FaceThreat(float dt)
        {
            if (self.Combat.CurrentTarget != null) return; // поворотом занимается стрельба
            Vector3 dir = ThreatPosition() - transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) return;
            transform.rotation = Quaternion.RotateTowards(transform.rotation, Quaternion.LookRotation(dir), 360f * dt);
        }

        // ---------- Медик ----------

        /// <summary>Возвращает true, если медик занят раненым и остальная логика не нужна.</summary>
        bool UpdateMedic(float dt)
        {
            if (patient != null && (patient.IsDead || !patient.IsWounded))
                ReleasePatient();

            if (patient == null)
            {
                // Приказ игрока важнее: пока идём по приказу, раненых не ищем.
                if (activity == Activity.MovingByOrder) return false;
                thinkTimer -= dt;
                if (thinkTimer > 0f) return false;
                thinkTimer = ThinkInterval;

                Unit found = FindPatient();
                if (found == null) return false;

                ReleaseCover();
                patient = found;
                patientToMedic[found.Id] = self.Id;
                activity = Activity.GoingToPatient;
                self.MoveTo(found.transform.position);
                return true;
            }

            float distance = Vector3.Distance(transform.position, patient.transform.position);
            if (activity == Activity.GoingToPatient)
            {
                if (distance <= TreatDistance)
                {
                    self.Stop();
                    activity = Activity.Treating;
                    treatTimer = TreatSeconds;
                }
                else if (self.HasArrived)
                {
                    self.MoveTo(patient.transform.position);
                }
                return true;
            }

            if (activity == Activity.Treating)
            {
                if (distance > TreatDistance + 1f)
                {
                    activity = Activity.GoingToPatient;
                    self.MoveTo(patient.transform.position);
                    return true;
                }
                treatTimer -= dt;
                if (treatTimer <= 0f)
                {
                    patient.Revive(ReviveHealth);
                    ReleasePatient();
                    activity = Activity.Idle;
                    searchCooldown = 0f;
                }
                return true;
            }

            return false;
        }

        Unit FindPatient()
        {
            Unit best = null;
            float bestDistance = MedicSearchRadius * MedicSearchRadius;
            foreach (Unit u in Unit.All)
            {
                if (u.OwnerId != self.OwnerId || !u.IsWounded) continue;
                if (patientToMedic.TryGetValue(u.Id, out int medicId) && medicId != self.Id
                    && Unit.TryGet(medicId, out Unit other) && other.IsAlive)
                    continue;
                float d = (u.transform.position - transform.position).sqrMagnitude;
                if (d < bestDistance)
                {
                    bestDistance = d;
                    best = u;
                }
            }
            return best;
        }

        void ReleasePatient()
        {
            if (patient != null && patientToMedic.TryGetValue(patient.Id, out int medicId) && medicId == self.Id)
                patientToMedic.Remove(patient.Id);
            patient = null;
            if (activity == Activity.GoingToPatient || activity == Activity.Treating)
                activity = Activity.Idle;
        }
    }
}
