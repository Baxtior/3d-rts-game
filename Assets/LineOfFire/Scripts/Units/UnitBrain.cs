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
            Digging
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

        public Activity CurrentActivity => activity;
        public bool InCover => activity == Activity.InCover;
        public CoverPoint Cover => cover;
        public Unit Patient => patient;
        public float TreatProgress => activity == Activity.Treating ? 1f - treatTimer / TreatSeconds : 0f;

        void Awake()
        {
            self = GetComponent<Unit>();
            // Разносим "размышления" разных бойцов по кадрам.
            thinkTimer = SimRandom.Value() * ThinkInterval;
        }

        void Start() => defaultFacing = transform.forward;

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
                digTarget.AddWork(dt);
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

            // В здании или машине: укрытия не ищем, стрельбой занимается UnitCombat.
            if (self.IsInside)
            {
                ReleaseCover();
                if (activity != Activity.Idle) activity = Activity.Idle;
                return;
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
                        activity = Activity.Idle;
                        TrySeekCover(orderDestination, OrderCoverRadius);
                    }
                    return;

                case Activity.MovingToCover:
                    if (cover == null) { activity = Activity.Idle; return; }
                    if (self.HasArrived)
                    {
                        activity = Activity.InCover;
                        recheckTimer = RecheckCoverInterval;
                    }
                    return;

                case Activity.InCover:
                    // Нас увели из укрытия (например, сближение по приказу атаки).
                    if (cover == null || (transform.position - cover.Position).sqrMagnitude > 2.5f * 2.5f)
                    {
                        ReleaseCover();
                        activity = Activity.Idle;
                        return;
                    }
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

            // Сближается с целью по приказу атаки — не мешаем.
            if (self.Combat.IsChasing) return;

            bool underFire = Time.time - self.LastAttackedTime < 3f || self.Suppression > 10f;
            float radius = self.Combat.ForcedTarget != null ? AttackCoverRadius
                         : underFire ? UnderFireCoverRadius : IdleCoverRadius;
            TrySeekCover(transform.position, radius);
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
            CoverPoint best = CoverPoints.FindBest(self, around, radius, threat, mustSee);
            if (best == null)
            {
                searchCooldown = FailedSearchCooldown;
                return;
            }

            CoverPoints.Reserve(best, self);
            cover = best;
            if ((transform.position - best.Position).sqrMagnitude < 0.5f * 0.5f)
            {
                activity = Activity.InCover;
                recheckTimer = RecheckCoverInterval;
            }
            else if (self.MoveTo(best.Position))
            {
                activity = Activity.MovingToCover;
            }
            else
            {
                ReleaseCover();
                searchCooldown = FailedSearchCooldown;
            }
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
