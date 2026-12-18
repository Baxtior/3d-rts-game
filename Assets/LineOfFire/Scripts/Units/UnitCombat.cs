using LineOfFire.Combat;
using LineOfFire.Core;
using LineOfFire.Visibility;
using UnityEngine;

namespace LineOfFire.Units
{
    /// <summary>
    /// Стрельба юнита. Сам ищет ближайшую видимую цель в радиусе и стреляет очередями.
    /// По приказу "атаковать" сближается с конкретной целью, пока не сможет по ней стрелять.
    /// Попадание считается без физических пуль: шанс = точность × дистанция × движение × укрытие.
    /// </summary>
    [RequireComponent(typeof(Unit))]
    public class UnitCombat : MonoBehaviour
    {
        const float RetargetInterval = 0.25f;
        const float RepathInterval = 0.5f;
        /// <summary>Шанс попасть в дрон — вдвое ниже, чем в пехотинца.</summary>
        const float DroneHitFactor = 0.5f;
        /// <summary>FPV-дрон на ходу сворачивает на технику ближе этого расстояния.</summary>
        const float KamikazeDivertRange = 30f;
        const float TracerDuration = 0.06f;

        [SerializeField] WeaponStats weapon = new WeaponStats();

        Unit self;
        Unit forcedTarget;
        Unit currentTarget;
        int shotsLeftInBurst;
        float shotTimer;
        float retargetTimer;
        float repathTimer;
        bool ramming;
        bool chasing;

        LineRenderer tracer;
        float tracerTimer;

        public WeaponStats Weapon => weapon;
        public Unit CurrentTarget => currentTarget;
        public Unit ForcedTarget => forcedTarget;

        /// <summary>
        /// Сближение с целью приказа ведёт мозг бойца (перебежками от укрытия к укрытию),
        /// а не прямой бег на врага. Включается для пехоты.
        /// </summary>
        public bool BrainHandlesApproach { get; set; }

        /// <summary>Последний результат броска: для отладки и подсказок в интерфейсе.</summary>
        public float LastHitChance { get; private set; }

        public void Configure(WeaponStats stats)
        {
            weapon = stats.Clone();
            shotsLeftInBurst = weapon.burstSize;
            if (tracer != null) tracer.sharedMaterial = Materials.Get(weapon.tracerColor);
        }

        void Awake()
        {
            self = GetComponent<Unit>();
            CreateTracer();
            // Разносим проверки целей разных юнитов по кадрам.
            retargetTimer = SimRandom.Value() * RetargetInterval;
        }

        /// <summary>Приказ атаковать конкретную цель.</summary>
        public void OrderAttack(Unit target)
        {
            forcedTarget = target;
            repathTimer = 0f;
            retargetTimer = 0f;
        }

        /// <summary>Приказ технике: наехать на вражеского бойца (стрелять при этом не перестаёт).</summary>
        public void OrderRam(Unit target)
        {
            OrderAttack(target);
            ramming = true;
        }

        /// <summary>Техника едет давить цель.</summary>
        public bool IsRamming => ramming && forcedTarget != null;

        /// <summary>Сбросить приказ атаки (например, при приказе двигаться).</summary>
        public void ClearOrders()
        {
            forcedTarget = null;
            chasing = false;
            ramming = false;
        }

        /// <summary>Юнит сейчас сам сближается с целью приказа атаки.</summary>
        public bool IsChasing => chasing;

        void Update()
        {
            float dt = Time.deltaTime;
            UpdateTracer(dt);
            // На клиенте сетевой игры стреляет хост, а трассеры приходят сообщениями (ShowNetShot).
            if (!global::LineOfFire.Network.NetSession.IsSimulating) return;
            if (!self.CanShoot)
            {
                currentTarget = null;
                return;
            }

            if (forcedTarget != null && !forcedTarget.IsTargetable)
            {
                forcedTarget = null;
                ramming = false;
                if (chasing)
                {
                    chasing = false;
                    self.Stop();
                }
            }
            if (currentTarget != null && !currentTarget.IsTargetable) currentTarget = null;

            retargetTimer -= dt;
            if (retargetTimer <= 0f)
            {
                retargetTimer = RetargetInterval;
                currentTarget = forcedTarget != null && CanEngage(forcedTarget) ? forcedTarget : FindBestTarget();
            }

            if (weapon.kamikaze && forcedTarget == null && retargetTimer == RetargetInterval) HuntForTarget();
            if (forcedTarget != null) UpdateAttackOrder(dt);

            if (currentTarget != null)
            {
                if (!self.IsMoving) FaceTowards(currentTarget.transform.position, dt);
                UpdateFiring(dt);
            }
        }

        // ---------- Выбор цели ----------

        /// <summary>По этой цели наше оружие вообще может работать (дроны — только ПВО).</summary>
        bool CanTarget(Unit target)
        {
            if (target.IsDrone) return weapon.antiAir;
            // Камикадзе не тратим на постройки, если их не указали приказом.
            return true;
        }

        bool CanEngage(Unit target)
        {
            if (target == null || !target.IsTargetable || !CanTarget(target)) return false;
            float range = weapon.range;
            if ((target.transform.position - transform.position).sqrMagnitude > range * range) return false;
            if (!VisibilitySystem.IsVisibleTo(self.OwnerId, target)) return false;
            return LineOfSight.Check(self, target);
        }

        Unit FindBestTarget()
        {
            Unit best = null;
            float bestScore = float.MaxValue;
            float rangeSqr = weapon.range * weapon.range;
            Squad squad = Squad.Of(self);
            Unit focus = squad?.CurrentFocus;

            foreach (Unit other in Unit.All)
            {
                if (!self.IsEnemyOf(other) || !other.IsTargetable || !CanTarget(other)) continue;
                float d = (other.transform.position - transform.position).sqrMagnitude;
                if (d > rangeSqr) continue;
                if (!VisibilitySystem.IsVisibleTo(self.OwnerId, other)) continue;

                // Пехотное оружие почти не берёт броню — предпочитаем пехоту.
                // Противотанковое, наоборот, бережём для техники.
                float score = d;
                bool antiArmor = weapon.vsArmor >= 1f;
                if (other.IsArmored && weapon.vsArmor < 0.3f) score *= 4f;
                if (antiArmor) score *= other.IsArmored ? 0.2f : 2f;
                // Безоружные цели (постройки, грузовики) — только когда больше стрелять не в кого.
                if (!other.Definition.HasWeapon) score *= 6f;
                // Отделение сосредотачивает огонь на одной цели.
                if (focus != null && other == focus) score *= 0.5f;
                // ПВО в первую очередь сбивает дроны: они наводят огонь и охотятся за техникой.
                if (other.IsDrone) score *= 0.5f;
                if (weapon.kamikaze && other.IsStructure) continue;
                if (score >= bestScore) continue;
                if (!LineOfSight.Check(self, other)) continue;

                best = other;
                bestScore = score;
            }
            return best;
        }

        /// <summary>
        /// FPV-дрон сам ищет цель: когда стоит — всё, что видит, на ходу — только технику поблизости.
        /// Техника в приоритете: ради неё дрон и покупали.
        /// </summary>
        void HuntForTarget()
        {
            float radius = self.IsMoving ? KamikazeDivertRange : self.SightRange;
            Unit best = null;
            float bestScore = float.MaxValue;
            foreach (Unit other in Unit.All)
            {
                if (!self.IsEnemyOf(other) || !other.IsTargetable || other.IsStructure || other.IsDrone) continue;
                if (self.IsMoving && !other.Definition.isVehicle) continue;
                Vector3 delta = other.transform.position - transform.position;
                delta.y = 0f;
                float d = delta.sqrMagnitude;
                if (d > radius * radius) continue;
                if (!VisibilitySystem.IsVisibleTo(self.OwnerId, other)) continue;
                float score = d * (other.Definition.isVehicle ? 0.1f : 1f);
                if (score < bestScore)
                {
                    best = other;
                    bestScore = score;
                }
            }
            if (best != null) OrderAttack(best);
        }

        void UpdateAttackOrder(float dt)
        {
            if (BrainHandlesApproach && !ramming)
            {
                if (chasing)
                {
                    chasing = false;
                    self.Stop();
                }
                return;
            }
            if (ramming)
            {
                // Таран: едем прямо на цель, даже если уже можем стрелять.
                repathTimer -= dt;
                if (repathTimer <= 0f)
                {
                    repathTimer = 0.3f;
                    if (self.MoveTo(forcedTarget.transform.position)) chasing = true;
                }
                return;
            }
            if (currentTarget == forcedTarget)
            {
                // В зоне поражения и видим цель — останавливаемся и стреляем.
                // Останавливаем только своё сближение, а не, например, перебежку в укрытие.
                if (chasing)
                {
                    chasing = false;
                    self.Stop();
                }
                return;
            }

            repathTimer -= dt;
            if (repathTimer <= 0f)
            {
                repathTimer = RepathInterval;
                if (self.MoveTo(forcedTarget.transform.position)) chasing = true;
            }
        }

        // ---------- Стрельба ----------

        void UpdateFiring(float dt)
        {
            shotTimer -= dt;
            if (shotTimer > 0f) return;

            Fire(currentTarget);
            shotsLeftInBurst--;
            if (shotsLeftInBurst > 0)
            {
                shotTimer = weapon.shotInterval;
            }
            else
            {
                shotsLeftInBurst = weapon.burstSize;
                // Небольшой разброс паузы, чтобы отделение не стреляло "хором".
                float reload = self.Modules != null ? self.Modules.ReloadFactor : 1f;
                shotTimer = weapon.burstPause * reload * (0.85f + 0.3f * SimRandom.Value());
            }
        }

        void Fire(Unit target)
        {
            if (weapon.kamikaze)
            {
                Detonate(target);
                return;
            }

            float chance = ComputeHitChance(target);
            LastHitChance = chance;
            bool hit = SimRandom.Chance(chance);

            Vector3 from = self.EyePosition;
            Vector3 to = target.EyePosition - Vector3.up * 0.6f;
            if (!hit)
            {
                // Промах: трассер уходит мимо.
                Vector3 side = Vector3.Cross(Vector3.up, (to - from).normalized);
                to += side * (SimRandom.Value() * 3f - 1.5f) + Vector3.up * (SimRandom.Value() * 1.5f - 0.5f);
            }
            ShowTracer(from, to);
            Fired?.Invoke(self, from, to);

            Squad.Of(self)?.ReportTarget(target);
            ApplySuppression(target);

            if (hit)
            {
                float damage = weapon.damage;
                if (target.IsArmored)
                    damage *= weapon.vsArmor * VehicleModules.ArmorFacingMultiplier(target, transform.position);
                target.TakeDamage(damage, self);
                if (target.Modules != null && !target.IsDead) target.Modules.OnHit(damage);
            }
        }

        /// <summary>
        /// Подрыв FPV-дрона: прямое попадание по цели (по броне — с учётом стороны),
        /// осколки по пехоте вокруг, подавление. Сам дрон погибает.
        /// </summary>
        void Detonate(Unit target)
        {
            bool hit = SimRandom.Chance(ComputeHitChance(target));
            Vector3 from = self.EyePosition;
            Vector3 blast = target.transform.position + Vector3.up * 0.8f;
            if (!hit)
            {
                Vector3 side = Vector3.Cross(Vector3.up, (blast - from).normalized);
                blast += side * (SimRandom.Value() * 6f - 3f);
            }
            ShowTracer(from, blast);
            Fired?.Invoke(self, from, blast);
            ApplySuppression(target);

            if (hit)
            {
                float damage = weapon.damage;
                if (target.IsArmored)
                    damage *= weapon.vsArmor * VehicleModules.ArmorFacingMultiplier(target, transform.position);
                target.TakeDamage(damage, self);
                if (target.Modules != null && !target.IsDead) target.Modules.OnHit(damage);
            }

            // Осколки: только по пехоте рядом с точкой взрыва, слабее к краю.
            float r = weapon.blastRadius;
            if (r > 0f)
            {
                var victims = new System.Collections.Generic.List<Unit>();
                foreach (Unit u in Unit.All)
                {
                    if (u == self || (hit && u == target) || !u.IsTargetable || !u.IsInfantry) continue;
                    Vector3 delta = u.transform.position - blast;
                    delta.y = 0f;
                    if (delta.sqrMagnitude <= r * r) victims.Add(u);
                }
                foreach (Unit u in victims)
                {
                    Vector3 delta = u.transform.position - blast;
                    delta.y = 0f;
                    float falloff = 1f - Mathf.Clamp01(delta.magnitude / r) * 0.7f;
                    // В окопе от осколков сбоку защищает бруствер.
                    float cover = CoverObject.GetProtection(u, blast + Vector3.up * 3f);
                    u.TakeDamage(weapon.damage * 0.7f * falloff * (1f - cover * 0.5f), self);
                }
            }
            self.Detonate();
        }

        /// <summary>
        /// Каждый выстрел, даже мимо, прижимает цель и бойцов рядом с ней.
        /// За укрытием подавление вдвое слабее.
        /// </summary>
        void ApplySuppression(Unit target)
        {
            const float splashRadius = 3f;
            foreach (Unit u in Unit.All)
            {
                if (!u.IsTargetable || u.OwnerId != target.OwnerId) continue;
                float d = (u.transform.position - target.transform.position).sqrMagnitude;
                if (d > splashRadius * splashRadius) continue;

                float amount = weapon.suppression * (u == target ? 1f : 0.4f);
                // Прикрывающие перебежку товарищей стреляют на подавление.
                if (self.Brain != null && self.Brain.IsOverwatching) amount *= 1.5f;
                float cover = CoverObject.GetProtection(u, self.EyePosition);
                amount *= 1f - cover * 0.9f;
                u.AddSuppression(amount, self);
            }
        }

        public float ComputeHitChance(Unit target)
        {
            if (weapon.kamikaze)
            {
                // FPV-дрон наводится до конца: укрытие почти не спасает, спасает только движение.
                float k = weapon.accuracy * (target.IsMoving ? 0.8f : 1f);
                return Mathf.Clamp(k, 0.05f, 0.95f);
            }
            float distance = Vector3.Distance(transform.position, target.transform.position);
            float chance = weapon.accuracy;

            // Чем дальше, тем хуже: на предельной дистанции 40% от точности вблизи.
            chance *= Mathf.Lerp(1f, 0.4f, Mathf.Clamp01(distance / weapon.range));
            if (self.IsMoving) chance *= weapon.moveAccuracy;
            chance *= self.AccuracyFactor;
            if (target.IsMoving) chance *= 0.85f;
            // Технику проще поразить, чем пехоту.
            if (target.IsDrone)
                return Mathf.Clamp(chance * DroneHitFactor, 0.02f, 0.95f); // у дрона укрытий нет, но он мал
            if (!target.IsInfantry) chance *= 1.6f; // технику и здания проще поразить

            chance *= 1f - CoverObject.GetProtection(target, self.EyePosition);
            chance *= target.StanceHitFactor(distance);
            return Mathf.Clamp(chance, 0.02f, 0.95f);
        }

        void FaceTowards(Vector3 point, float dt)
        {
            Vector3 dir = point - transform.position;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) return;
            Quaternion look = Quaternion.LookRotation(dir);
            float speed = self.Definition.isVehicle ? 90f : 360f;
            transform.rotation = Quaternion.RotateTowards(transform.rotation, look, speed * dt);
        }

        // ---------- Трассер ----------

        void CreateTracer()
        {
            var go = new GameObject("Tracer");
            go.transform.SetParent(transform, false);
            tracer = go.AddComponent<LineRenderer>();
            tracer.positionCount = 2;
            tracer.useWorldSpace = true;
            tracer.startWidth = 0.06f;
            tracer.endWidth = 0.03f;
            tracer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            tracer.receiveShadows = false;
            tracer.sharedMaterial = Materials.Get(weapon.tracerColor);
            tracer.enabled = false;
        }

        /// <summary>Выстрел (стрелок, откуда, куда) — хост пересылает его клиенту для трассера.</summary>
        public static event System.Action<Unit, Vector3, Vector3> Fired;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => Fired = null;

        /// <summary>Клиент: показать выстрел, присланный хостом.</summary>
        public void ShowNetShot(Vector3 from, Vector3 to) => ShowTracer(from, to);

        TankAnimator tankVisual;

        void ShowTracer(Vector3 from, Vector3 to)
        {
            // Выстрелы невидимых для игрока юнитов не показываем, чтобы не выдавать их позицию.
            if (!self.RenderVisible) return;
            // У модели танка трассер начинается у дула (только вид, расчёт попадания не меняется).
            if (tankVisual == null) tankVisual = GetComponentInChildren<TankAnimator>();
            if (tankVisual != null && tankVisual.Muzzle != null) from = tankVisual.Muzzle.position;
            tracer.SetPosition(0, from);
            tracer.SetPosition(1, to);
            tracer.enabled = true;
            tracerTimer = TracerDuration;
        }

        void UpdateTracer(float dt)
        {
            if (!tracer.enabled) return;
            tracerTimer -= dt;
            if (tracerTimer <= 0f) tracer.enabled = false;
        }
    }
}
