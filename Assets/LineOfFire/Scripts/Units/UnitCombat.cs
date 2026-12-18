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
        const float TracerDuration = 0.06f;

        [SerializeField] WeaponStats weapon = new WeaponStats();

        Unit self;
        Unit forcedTarget;
        Unit currentTarget;
        int shotsLeftInBurst;
        float shotTimer;
        float retargetTimer;
        float repathTimer;
        bool chasing;

        LineRenderer tracer;
        float tracerTimer;

        public WeaponStats Weapon => weapon;
        public Unit CurrentTarget => currentTarget;
        public Unit ForcedTarget => forcedTarget;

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

        /// <summary>Сбросить приказ атаки (например, при приказе двигаться).</summary>
        public void ClearOrders()
        {
            forcedTarget = null;
            chasing = false;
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

            if (forcedTarget != null) UpdateAttackOrder(dt);

            if (currentTarget != null)
            {
                if (!self.IsMoving) FaceTowards(currentTarget.transform.position, dt);
                UpdateFiring(dt);
            }
        }

        // ---------- Выбор цели ----------

        bool CanEngage(Unit target)
        {
            if (target == null || !target.IsTargetable) return false;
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

            foreach (Unit other in Unit.All)
            {
                if (!self.IsEnemyOf(other) || !other.IsTargetable) continue;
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
                if (score >= bestScore) continue;
                if (!LineOfSight.Check(self, other)) continue;

                best = other;
                bestScore = score;
            }
            return best;
        }

        void UpdateAttackOrder(float dt)
        {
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
                float cover = CoverObject.GetProtection(u, self.EyePosition);
                amount *= 1f - cover * 0.9f;
                u.AddSuppression(amount, self);
            }
        }

        public float ComputeHitChance(Unit target)
        {
            float distance = Vector3.Distance(transform.position, target.transform.position);
            float chance = weapon.accuracy;

            // Чем дальше, тем хуже: на предельной дистанции 40% от точности вблизи.
            chance *= Mathf.Lerp(1f, 0.4f, Mathf.Clamp01(distance / weapon.range));
            if (self.IsMoving) chance *= weapon.moveAccuracy;
            chance *= self.AccuracyFactor;
            if (target.IsMoving) chance *= 0.85f;
            // Технику проще поразить, чем пехоту.
            if (!target.IsInfantry) chance *= 1.6f; // технику и здания проще поразить

            chance *= 1f - CoverObject.GetProtection(target, self.EyePosition);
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

        void ShowTracer(Vector3 from, Vector3 to)
        {
            // Выстрелы невидимых для игрока юнитов не показываем, чтобы не выдавать их позицию.
            if (!self.RenderVisible) return;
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
