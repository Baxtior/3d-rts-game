using System;
using System.Collections.Generic;
using LineOfFire.Containers;
using LineOfFire.Core;
using UnityEngine;
using UnityEngine.AI;

namespace LineOfFire.Units
{
    public enum Faction
    {
        Aegis,      // Коалиция «Эгида»
        Monolith,   // Северный блок «Монолит»
        Syndicate   // «Синдикат»
    }

    /// <summary>Насколько боец прижат огнём.</summary>
    public enum SuppressionState
    {
        Normal,     // < 40: воюет как обычно
        Pinned,     // 40–80: прижат, стреляет и двигается хуже
        Suppressed  // ≥ 80: подавлен, ползёт и почти не попадает
    }

    /// <summary>Стойка бойца: от неё зависят силуэт (шанс попасть в него), обзор, точность и скорость.</summary>
    public enum Stance : byte
    {
        Stand = 0,
        Crouch = 1,
        Prone = 2
    }

    /// <summary>
    /// Любой управляемый юнит: боец, машина. Движение, здоровье, подавление, ранение, видимость, выделение.
    /// У каждого юнита есть числовой Id — приказы ссылаются на юниты по Id,
    /// чтобы позже их можно было передавать по сети.
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    public class Unit : MonoBehaviour
    {
        public const float PinnedThreshold = 40f;
        public const float SuppressedThreshold = 80f;
        const float SuppressionDecayDelay = 1.5f;
        const float SuppressionDecayPerSecond = 18f;
        const float BleedOutSeconds = 60f;
        const float WoundChance = 0.75f;
        /// <summary>Урон в секунду заглушённому дрону: без связи он теряет управление и падает.</summary>
        const float JamDamagePerSecond = 20f;
        const float JamTickInterval = 0.25f;
        const float CrushTickInterval = 0.1f;
        /// <summary>Медленнее этого техника не давит: бойца просто отодвигает.</summary>
        const float CrushMinSpeed = 1.2f;

        static int nextId = 1;

        /// <summary>
        /// Сетевая игра: клиент создаёт юнит с тем же Id, что у хоста, чтобы приказы ссылались на одни и те же юниты.
        /// Задаётся перед созданием юнита и сбрасывается в Awake.
        /// </summary>
        public static int ForcedNextId;
        static readonly List<Unit> all = new List<Unit>();
        static readonly Dictionary<int, Unit> byId = new Dictionary<int, Unit>();

        public static IReadOnlyList<Unit> All => all;

        public static bool TryGet(int id, out Unit unit) => byId.TryGetValue(id, out unit);

        /// <summary>Вызывается при гибели любого юнита (для счёта, звука, ИИ).</summary>
        public static event Action<Unit> Died;

        /// <summary>Вызывается, когда новый юнит или постройка настроены (для сетевой игры).</summary>
        public static event Action<Unit> Spawned;

        // Сброс статики, если в Unity выключена перезагрузка домена (Enter Play Mode Options).
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            nextId = 1;
            ForcedNextId = 0;
            all.Clear();
            byId.Clear();
            Died = null;
            Spawned = null;
        }

        [SerializeField] UnitDefinition definition = new UnitDefinition();
        [SerializeField] Faction faction = Faction.Aegis;
        [SerializeField] int ownerId;
        [SerializeField] GameObject selectionMarker;

        NavMeshAgent agent;
        UnitCombat combat;
        UnitBrain brain;
        /// <summary>У бойца есть модель с анимациями: позу задают клипы, а не наклон и сжатие Body.</summary>
        bool animatedBody;
        VehicleModules modules;
        VehicleTransport transport;
        Collider clickCollider;
        UnitContainer container;
        bool hiddenInside;
        Renderer[] renderers = Array.Empty<Renderer>();
        bool renderVisible = true;

        Transform body;
        Vector3 bodyPosition;
        Quaternion bodyRotation;
        Vector3 bodyScale;

        float lastSuppressedTime = -100f;
        bool hasBeenWounded;

        public int Id { get; private set; }
        public UnitDefinition Definition => definition;
        public string DisplayName => definition.displayName;
        public Faction Faction => faction;
        public int OwnerId => ownerId;
        public bool IsSelected { get; private set; }

        /// <summary>Юнит в строю: не ранен и не погиб. Только такие юниты стреляют, видят и слушают приказы.</summary>
        public bool IsAlive => !IsDead && !IsWounded;
        public bool IsDead { get; private set; }
        public bool IsWounded { get; private set; }
        /// <summary>Сколько секунд раненый ещё продержится без медика.</summary>
        public float BleedOutRemaining { get; private set; }
        public float BleedOutFraction => BleedOutRemaining / BleedOutSeconds;

        public bool IsArmored => definition.isArmored;
        public bool IsInfantry => definition.IsInfantry;
        public bool IsStructure => definition.isStructure;

        /// <summary>Готовность постройки 0..1. У всех остальных юнитов всегда 1.</summary>
        public float ConstructionProgress { get; private set; } = 1f;
        public bool IsConstructed => ConstructionProgress >= 1f;
        /// <summary>Вызывается, когда стройка закончена.</summary>
        public event Action<Unit> Constructed;
        public float Health { get; private set; }
        public float MaxHealth => definition.maxHealth;
        /// <summary>Дальность обзора. С высоты (холм, верхний этаж) видно дальше: +3 м за каждый метр, но не больше +25 м.</summary>
        public float SightRange => definition.sightRange + Mathf.Clamp(transform.position.y * 3f, 0f, 25f);

        /// <summary>Подавление 0..100.</summary>
        public float Suppression { get; private set; }
        public SuppressionState SuppressionState =>
            Suppression >= SuppressedThreshold ? SuppressionState.Suppressed :
            Suppression >= PinnedThreshold ? SuppressionState.Pinned : SuppressionState.Normal;

        public NavMeshAgent Agent => agent;
        public VehicleModules Modules => modules;
        public VehicleTransport Transport => transport;

        /// <summary>Здание или машина, в которой сидит юнит (или null).</summary>
        public UnitContainer Container => container;
        public bool IsInside => container != null;
        public bool IsHiddenInside => hiddenInside;
        /// <summary>По юниту можно стрелять: в строю и не сидит в закрытой машине.</summary>
        public bool IsTargetable => IsAlive && (container == null || container.OccupantsTargetable);
        /// <summary>Юнит может стрелять и наблюдать.</summary>
        public bool CanShoot => IsAlive && IsConstructed && definition.HasWeapon
                                && (container == null || container.OccupantsCanShoot)
                                && (modules == null || modules.CanFire) && !IsJammed;
        public bool CanObserve => IsAlive && (container == null || container.OccupantsCanShoot) && !IsJammed;

        // ---------- Дроны и РЭБ ----------

        public bool IsDrone => definition.isDrone;
        /// <summary>Остаток заряда батареи дрона, с.</summary>
        public float Battery { get; private set; }
        public float BatteryFraction => definition.batterySeconds > 0f ? Battery / definition.batterySeconds : 1f;
        float jammedUntil = -100f;
        float ewTimer;
        /// <summary>Дрон заглушён РЭБ: не видит, не атакует, не слушается приказов.</summary>
        public bool IsJammed => IsDrone && Time.time < jammedUntil;

        /// <summary>РЭБ глушит дрон на время duration.</summary>
        public void Jam(float duration)
        {
            if (!IsDrone || IsDead || definition.isHelicopter) return;
            if (!IsJammed) Stop(); // связь потеряна — дрон зависает на месте
            jammedUntil = Mathf.Max(jammedUntil, Time.time + duration);
        }

        // ---------- Наезд техники на пехоту ----------

        float crushTimer;
        float crushGraceUntil = -100f;

        /// <summary>
        /// Техника на ходу давит вражескую пехоту под корпусом: кто под центром — погибает,
        /// кого задело краем — ранен, раненого — насмерть. Свою пехоту техника объезжает.
        /// </summary>
        void UpdateCrush(float dt)
        {
            // Таранит по приказу — врагов не объезжает (свои всё равно уступают дорогу).
            if (agent.enabled) agent.avoidancePriority = combat != null && combat.IsRamming ? 40 : 50;

            crushTimer -= dt;
            if (crushTimer > 0f) return;
            crushTimer = CrushTickInterval;
            if (!AgentReady || agent.velocity.magnitude < CrushMinSpeed) return;

            float halfWidth = definition.bodySize.x / 2f;
            float halfLength = definition.bodySize.z / 2f;
            const float edge = 0.35f; // плюс полкорпуса бойца
            Vector3 pos = transform.position;
            float reach = halfLength + edge;
            for (int i = all.Count - 1; i >= 0; i--)
            {
                Unit u = all[i];
                if (!u.IsInfantry || u.IsDead || u.IsInside || !IsEnemyOf(u)) continue;
                Vector3 d = u.transform.position - pos;
                if (d.x * d.x + d.z * d.z > reach * reach) continue;
                Vector3 local = transform.InverseTransformDirection(d);
                if (Mathf.Abs(local.x) > halfWidth + edge || Mathf.Abs(local.z) > halfLength + edge) continue;
                bool underCenter = Mathf.Abs(local.x) <= halfWidth * 0.55f;
                u.CrushedBy(this, underCenter);
            }
        }

        /// <summary>Бойца переехала техника.</summary>
        public void CrushedBy(Unit vehicle, bool underCenter)
        {
            if (IsDead || !IsInfantry) return;
            // Только что задело краем — пока машина проезжает мимо, повторно не считаем.
            if (!underCenter && Time.time < crushGraceUntil) return;
            LastAttacker = vehicle;
            LastAttackedTime = Time.time;
            float before = Health;
            Health = 0f;
            Damaged?.Invoke(before, vehicle);
            if (underCenter || IsWounded || hasBeenWounded)
            {
                Die();
                return;
            }
            crushGraceUntil = Time.time + 1.5f;
            BecomeWounded();
        }

        /// <summary>FPV-дрон взорвался на цели.</summary>
        public void Detonate() => Die();

        /// <summary>Станция РЭБ: глушит все вражеские дроны в радиусе.</summary>
        void UpdateEw(float dt)
        {
            ewTimer -= dt;
            if (ewTimer > 0f) return;
            ewTimer = JamTickInterval;
            float r = definition.ewRadius;
            foreach (Unit u in all)
            {
                if (!u.IsDrone || u.IsDead || !IsEnemyOf(u)) continue;
                Vector3 d = u.transform.position - transform.position;
                d.y = 0f;
                if (d.sqrMagnitude <= r * r) u.Jam(JamTickInterval * 2f);
            }
        }

        void UpdateDrone(float dt)
        {
            if (definition.batterySeconds > 0f)
            {
                Battery -= dt;
                if (Battery <= 0f)
                {
                    Battery = 0f;
                    Die();
                    return;
                }
            }
            if (IsJammed) TakeDamage(JamDamagePerSecond * dt, null);
        }
        public UnitCombat Combat => combat;
        public UnitBrain Brain => brain;
        public bool IsMoving => AgentReady && (agent.velocity.sqrMagnitude > 0.25f || IsSteering);
        bool AgentReady => agent != null && agent.enabled && agent.isOnNavMesh;

        // ---------- Физика движения ----------
        VehicleDrive drive;
        Vector3 gradePos;
        float grade;

        /// <summary>Уклон по ходу движения (подъём больше нуля), сглаженный.</summary>
        public float Grade => grade;

        /// <summary>Техника сама рулит к точке приказа — корпус крутить нельзя.</summary>
        public bool IsSteering => drive != null && drive.Steering;

        /// <summary>Скорость разворота корпуса на месте, °/с.</summary>
        public float HullTurnRate => definition.isVehicle
            ? (definition.tracked ? UnitPhysics.PivotRate(definition) : 20f)
            : UnitPhysics.InfantryTurnRate(definition.loadKg);

        void UpdateGrade()
        {
            Vector3 p = transform.position;
            Vector3 d = p - gradePos;
            float h = Mathf.Sqrt(d.x * d.x + d.z * d.z);
            if (h < 0.5f) return;
            grade = Mathf.Lerp(grade, Mathf.Clamp(d.y / h, -1f, 1f), 0.5f);
            gradePos = p;
        }

        /// <summary>Последний, кто по нам стрелял, и когда.</summary>
        public Unit LastAttacker { get; private set; }
        public float LastAttackedTime { get; private set; } = -100f;

        /// <summary>Точка, откуда юнит смотрит и стреляет, и куда целятся в него.</summary>
        public Vector3 EyePosition => transform.position + Vector3.up * EyeHeight;

        // Лёжа боец видит и стреляет низко: из-за стенки или мешков не высунешься, зато в открытом поле его почти не видно.
        float EyeHeight => IsInfantry && (Stance == Stance.Prone || SuppressionState == SuppressionState.Suppressed)
            ? 0.5f : definition.eyeHeight;

        /// <summary>Стойка бойца (решает мозг; подавленный огнём всегда лежит).</summary>
        public Stance Stance
        {
            get => IsInfantry && SuppressionState == SuppressionState.Suppressed ? Stance.Prone : stance;
            set => stance = IsInfantry ? value : Stance.Stand;
        }
        Stance stance = Stance.Stand;

        /// <summary>
        /// Насколько труднее попасть в бойца из-за стойки. Лёжа — особенно издалека:
        /// вблизи лежачего видно хорошо.
        /// </summary>
        public float StanceHitFactor(float distance)
        {
            switch (Stance)
            {
                case Stance.Prone: return distance > 20f ? 0.55f : 0.8f;
                case Stance.Crouch: return 0.85f;
                default: return 1f;
            }
        }

        /// <summary>Событие: юнит получил урон (amount, attacker).</summary>
        public event Action<float, Unit> Damaged;

        public void Configure(UnitDefinition def, Faction unitFaction, int owner, GameObject marker)
        {
            definition = def;
            faction = unitFaction;
            ownerId = owner;
            selectionMarker = marker;
            Health = def.maxHealth;

            if (def.isStructure)
            {
                // Постройка не ходит: вместо агента — препятствие, вырезающее место в навигационной сетке.
                agent.enabled = false;
                var obstacle = GetComponent<NavMeshObstacle>();
                if (obstacle == null) obstacle = gameObject.AddComponent<NavMeshObstacle>();
                obstacle.shape = NavMeshObstacleShape.Box;
                obstacle.size = def.footprint;
                obstacle.center = new Vector3(0f, def.footprint.y / 2f, 0f);
                obstacle.carving = true;
            }

            // Клиент сетевой игры юнитами не управляет: позиции приходят от хоста.
            if (!global::LineOfFire.Network.NetSession.IsSimulating) agent.enabled = false;

            agent.radius = def.radius;
            agent.height = def.height;
            agent.speed = def.speed;
            // Разгон и поворот — от массы (см. UnitPhysics); технику ведёт VehicleDrive.
            agent.acceleration = UnitPhysics.InfantryAcceleration(def.loadKg);
            agent.angularSpeed = UnitPhysics.InfantryTurnRate(def.loadKg);
            agent.stoppingDistance = 0.2f;
            // Один приоритет у всех: техника объезжает пехоту, а не расталкивает её
            // (с более высоким приоритетом машина «не замечала» бойцов и тащила их перед собой).
            agent.avoidancePriority = 50;
            if (def.isDrone)
            {
                // Дрон летит над навигационной сеткой: тот же поиск пути, но на высоте и без толкотни с пехотой.
                agent.baseOffset = def.flightHeight;
                agent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance;
                agent.acceleration = 30f;
                agent.angularSpeed = 540f;
                agent.stoppingDistance = 1f;
                if (def.isHelicopter)
                {
                    // Тяжёлая машина: медленно разгоняется и тормозит, плавно разворачивается.
                    agent.acceleration = 7f;
                    agent.angularSpeed = 70f;
                    agent.stoppingDistance = 4f;
                }
                PlaceOnNavMesh(transform.position);
            }
            Battery = def.batterySeconds;
            if (def.isVehicle && !def.isDrone)
            {
                drive = GetComponent<VehicleDrive>();
                if (drive == null) drive = gameObject.AddComponent<VehicleDrive>();
                drive.Setup(this, agent, def);
            }
            gradePos = transform.position;

            combat = GetComponent<UnitCombat>();
            if (combat == null) combat = gameObject.AddComponent<UnitCombat>();
            combat.Configure(def.weapon);

            brain = GetComponent<UnitBrain>();
            if (brain == null) brain = gameObject.AddComponent<UnitBrain>();

            if (def.isVehicle)
            {
                modules = GetComponent<VehicleModules>();
                if (modules == null) modules = gameObject.AddComponent<VehicleModules>();
            }
            if (def.transportCapacity > 0)
            {
                transport = GetComponent<VehicleTransport>();
                if (transport == null) transport = gameObject.AddComponent<VehicleTransport>();
                transport.SetCapacity(def.transportCapacity);
            }
            clickCollider = GetComponent<Collider>();

            body = transform.Find("Body");
            if (body != null)
            {
                var soldierAnimator = body.GetComponentInChildren<SoldierAnimator>(true);
                animatedBody = soldierAnimator != null && soldierAnimator.IsAnimated;
                bodyPosition = body.localPosition;
                bodyRotation = body.localRotation;
                bodyScale = body.localScale;
            }

            // Только меши (и модели со скелетом): трассеры (LineRenderer) управляются стрельбой сами.
            var meshes = new List<Renderer>();
            foreach (var r in GetComponentsInChildren<Renderer>(true))
                if (r is MeshRenderer || r is SkinnedMeshRenderer) meshes.Add(r);
            renderers = meshes.ToArray();
            if (selectionMarker != null) selectionMarker.SetActive(IsSelected);
            Spawned?.Invoke(this);
        }

        /// <summary>
        /// Поставить агента на сетку в точке (у земли). Летающему агенту с высотой полёта
        /// Warp не удаётся: ставим его с нулевой высотой и поднимаем уже на сетке.
        /// </summary>
        public bool PlaceOnNavMesh(Vector3 position)
        {
            if (agent == null || !agent.enabled) return false;
            float range = definition != null && definition.isDrone ? definition.flightHeight * 2f + 5f : 5f;
            if (!NavMesh.SamplePosition(position, out NavMeshHit ground, range, NavMesh.AllAreas)) return false;
            float offset = definition != null && definition.isDrone ? definition.flightHeight : agent.baseOffset;
            agent.baseOffset = 0f;
            bool placed = agent.Warp(ground.position);
            agent.baseOffset = offset;
            return placed;
        }

        void Awake()
        {
            agent = GetComponent<NavMeshAgent>();
            if (ForcedNextId > 0)
            {
                Id = ForcedNextId;
                ForcedNextId = 0;
                nextId = Mathf.Max(nextId, Id + 1);
            }
            else
            {
                Id = nextId++;
            }
            Health = definition.maxHealth;
        }

        void OnEnable()
        {
            all.Add(this);
            byId[Id] = this;
        }

        void OnDisable()
        {
            all.Remove(this);
            byId.Remove(Id);
        }

        void Update()
        {
            float dt = Time.deltaTime;

            if (!global::LineOfFire.Network.NetSession.IsSimulating)
            {
                UpdatePuppet(dt);
                return;
            }

            if (IsWounded)
            {
                BleedOutRemaining -= dt;
                if (BleedOutRemaining <= 0f) Die();
                return;
            }
            if (IsDead) return;

            if (!IsConstructed)
            {
                UpdateConstruction(dt);
                return;
            }

            if (IsDrone)
            {
                UpdateDrone(dt);
                if (IsDead) return;
            }
            if (definition.ewRadius > 0f) UpdateEw(dt);
            if (definition.isVehicle) UpdateCrush(dt);

            if (Suppression > 0f && Time.time - lastSuppressedTime > SuppressionDecayDelay)
                Suppression = Mathf.Max(0f, Suppression - SuppressionDecayPerSecond * dt);

            UpdateGrade();
            if (agent.enabled) agent.speed = definition.speed * SpeedFactor;
            UpdatePose();
        }

        /// <summary>Множитель скорости от подавления.</summary>
        public float SpeedFactor
        {
            get
            {
                if (definition.isVehicle) return modules != null ? modules.SpeedFactor : 1f;
                float f;
                switch (SuppressionState)
                {
                    case SuppressionState.Suppressed: f = 0.3f; break;
                    case SuppressionState.Pinned: f = 0.6f; break;
                    default: f = 1f; break;
                }
                // Ползком медленно, пригнувшись — чуть медленнее.
                if (Stance == Stance.Prone) f = Mathf.Min(f, 0.3f);
                else if (Stance == Stance.Crouch) f *= 0.8f;
                // В гору с грузом — тяжелее.
                return f * UnitPhysics.InfantrySlopeFactor(grade, definition.loadKg);
            }
        }

        /// <summary>Множитель точности от подавления.</summary>
        public float AccuracyFactor
        {
            get
            {
                if (modules != null) return modules.AccuracyFactor;
                float f;
                switch (SuppressionState)
                {
                    case SuppressionState.Suppressed: f = 0.25f; break;
                    case SuppressionState.Pinned: f = 0.6f; break;
                    default: f = 1f; break;
                }
                // Лёжа и с колена стрелять устойчивее.
                if (Stance == Stance.Prone) f *= 1.15f;
                else if (Stance == Stance.Crouch) f *= 1.05f;
                return f;
            }
        }

        // ---------- Подавление ----------

        public void AddSuppression(float amount, Unit attacker)
        {
            if (!IsAlive || !IsInfantry || amount <= 0f) return;
            Suppression = Mathf.Clamp(Suppression + amount, 0f, 100f);
            lastSuppressedTime = Time.time;
            if (attacker != null)
            {
                LastAttacker = attacker;
                LastAttackedTime = Time.time;
            }
        }

        // ---------- Урон, ранение, гибель ----------

        public void TakeDamage(float amount, Unit attacker)
        {
            if (!IsAlive || amount <= 0f) return;
            amount *= definition.damageTaken; // бронежилеты «Эгиды»
            Health = Mathf.Max(0f, Health - amount);
            if (attacker != null)
            {
                LastAttacker = attacker;
                LastAttackedTime = Time.time;
            }
            Damaged?.Invoke(amount, attacker);
            if (Health > 0f) return;

            // Пехота сначала ранена (один раз за бой), техника уничтожается сразу.
            if (IsInfantry && !hasBeenWounded && SimRandom.Chance(WoundChance)) BecomeWounded();
            else Die();
        }

        void BecomeWounded()
        {
            IsWounded = true;
            hasBeenWounded = true;
            BleedOutRemaining = BleedOutSeconds;
            Suppression = 0f;
            Stop();
            SetSelected(false);
            if (body != null && !animatedBody)
            {
                // Лежит на земле (у анимированного бойца это делает клип падения).
                body.localRotation = Quaternion.Euler(90f, 0f, 0f);
                body.localPosition = new Vector3(0f, 0.3f, 0f);
                body.localScale = bodyScale;
            }
        }

        /// <summary>Медик поднял раненого.</summary>
        public void Revive(float health)
        {
            if (!IsWounded) return;
            IsWounded = false;
            Health = Mathf.Clamp(health, 1f, definition.maxHealth);
            if (body != null && !animatedBody)
            {
                body.localRotation = bodyRotation;
                body.localPosition = bodyPosition;
            }
        }

        void Die()
        {
            if (IsDead) return;
            IsDead = true;
            IsWounded = false;
            if (container != null) container.Exit(this, transform.position);
            if (transport != null) transport.EjectAll(LastAttacker);
            if (definition.isVehicle) global::LineOfFire.Combat.Wreck.Spawn(this);
            else if (IsStructure) global::LineOfFire.Combat.Wreck.SpawnRuins(this);
            else if (IsDrone && renderVisible)
                global::LineOfFire.Combat.Explosion.Spawn(transform.position, definition.weapon.kamikaze ? 7f : definition.isHelicopter ? 6f : 2.5f);
            Died?.Invoke(this);
            Destroy(gameObject);
        }

        // ---------- Сетевая игра (клиент) ----------

        Vector3 netPosition;
        Quaternion netRotation;
        bool hasNetState;

        /// <summary>Клиент: применить состояние, присланное хостом.</summary>
        public void ApplyNetState(Vector3 position, float yaw, float health, bool wounded,
                                  float suppression, float construction, Stance netStance = Stance.Stand)
        {
            stance = netStance;
            netPosition = position;
            netRotation = Quaternion.Euler(0f, yaw, 0f);
            if (!hasNetState)
            {
                transform.SetPositionAndRotation(position, netRotation);
                hasNetState = true;
            }

            Health = health;
            Suppression = suppression;
            if (wounded && !IsWounded) BecomeWounded();
            else if (!wounded && IsWounded) Revive(health);

            if (IsStructure && construction != ConstructionProgress)
            {
                bool wasConstructed = IsConstructed;
                ConstructionProgress = construction;
                ApplyConstructionVisual();
                if (!wasConstructed && IsConstructed) Constructed?.Invoke(this);
            }
        }

        /// <summary>Клиент: юнит погиб у хоста.</summary>
        public void NetDie()
        {
            if (IsDead) return;
            IsDead = true;
            IsWounded = false;
            if (container != null) container.Exit(this, transform.position);
            if (definition.isVehicle) global::LineOfFire.Combat.Wreck.Spawn(this);
            else if (IsStructure) global::LineOfFire.Combat.Wreck.SpawnRuins(this);
            else if (IsDrone && renderVisible)
                global::LineOfFire.Combat.Explosion.Spawn(transform.position, definition.weapon.kamikaze ? 7f : definition.isHelicopter ? 6f : 2.5f);
            Died?.Invoke(this);
            Destroy(gameObject);
        }

        /// <summary>Клиент: плавно подтягиваем юнит к позиции от хоста (она приходит 10 раз в секунду).</summary>
        void UpdatePuppet(float dt)
        {
            if (IsDead) return;
            // Батарею клиент считает сам — только для полоски заряда, падение дрона пришлёт хост.
            if (IsDrone && Battery > 0f) Battery = Mathf.Max(0f, Battery - dt);
            // РЭБ клиент тоже считает сам: заглушённые дроны ничего не видят и помечены над головой.
            if (definition.ewRadius > 0f) UpdateEw(dt);
            if (hasNetState && container == null)
            {
                float k = 1f - Mathf.Exp(-12f * dt);
                transform.position = Vector3.Lerp(transform.position, netPosition, k);
                transform.rotation = Quaternion.Slerp(transform.rotation, netRotation, k);
            }
            if (!IsWounded) UpdatePose();
        }

        // ---------- Стройка ----------

        /// <summary>Начать стройку: постройка появляется с 10% прочности и растёт до готовности.</summary>
        public void BeginConstruction()
        {
            if (!IsStructure) return;
            ConstructionProgress = 0f;
            Health = MaxHealth * 0.1f;
            ApplyConstructionVisual();
        }

        void UpdateConstruction(float dt)
        {
            float step = dt / Mathf.Max(1f, definition.buildTime);
            ConstructionProgress = Mathf.Min(1f, ConstructionProgress + step);
            Health = Mathf.Min(MaxHealth, Health + MaxHealth * 0.9f * step);
            ApplyConstructionVisual();
            if (IsConstructed) Constructed?.Invoke(this);
        }

        void ApplyConstructionVisual()
        {
            if (body == null) return;
            float k = Mathf.Lerp(0.15f, 1f, ConstructionProgress);
            body.localScale = new Vector3(bodyScale.x, bodyScale.y * k, bodyScale.z);
            body.localPosition = new Vector3(bodyPosition.x, bodyPosition.y * k, bodyPosition.z);
        }

        /// <summary>Подавленный боец пригибается к земле.</summary>
        void UpdatePose()
        {
            // Анимированный боец пригибается и ползёт клипами (SoldierAnimator).
            if (body == null || !IsInfantry || animatedBody) return;
            float crouch = SuppressionState == SuppressionState.Suppressed ? 0.45f
                         : SuppressionState == SuppressionState.Pinned ? 0.75f : 1f;
            Vector3 targetScale = new Vector3(bodyScale.x, bodyScale.y * crouch, bodyScale.z);
            body.localScale = Vector3.Lerp(body.localScale, targetScale, 8f * Time.deltaTime);
            body.localPosition = new Vector3(bodyPosition.x, bodyPosition.y * (body.localScale.y / bodyScale.y), bodyPosition.z);
        }

        // ---------- Выделение и видимость ----------

        public void SetSelected(bool selected)
        {
            IsSelected = selected;
            if (selectionMarker != null) selectionMarker.SetActive(selected && renderVisible);
        }

        /// <summary>Показывать ли юнит на экране (туман войны). На симуляцию не влияет.</summary>
        public void SetRenderVisible(bool visible)
        {
            if (renderVisible == visible) return;
            renderVisible = visible;
            ApplyRenderers();
        }

        void ApplyRenderers()
        {
            bool show = renderVisible && !hiddenInside;
            foreach (var r in renderers)
            {
                if (r == null) continue;
                if (selectionMarker != null && r.gameObject == selectionMarker) continue;
                r.enabled = show;
            }
            if (selectionMarker != null) selectionMarker.SetActive(IsSelected && show);
        }

        // ---------- Здания и машины ----------

        /// <summary>Вызывается контейнером: юнит садится внутрь.</summary>
        public void EnterContainer(UnitContainer target, Vector3 seat, Transform parent, bool hide)
        {
            Stop();
            agent.enabled = false;
            container = target;
            transform.SetParent(parent, true);
            transform.position = seat;
            hiddenInside = hide;
            // Клик по дому или машине должен попадать в них, а не в бойца внутри.
            if (clickCollider != null) clickCollider.enabled = false;
            if (hide && IsSelected) SetSelected(false);
            ApplyRenderers();
        }

        /// <summary>Вызывается контейнером: юнит выходит в точку на земле.</summary>
        public void ExitContainer(Vector3 groundPosition)
        {
            container = null;
            hiddenInside = false;
            transform.SetParent(null, true);
            transform.position = groundPosition;
            agent.enabled = global::LineOfFire.Network.NetSession.IsSimulating;
            if (agent.enabled && agent.isOnNavMesh) agent.Warp(groundPosition);
            if (clickCollider != null) clickCollider.enabled = true;
            ApplyRenderers();
        }

        public bool RenderVisible => renderVisible;

        // ---------- Движение ----------

        /// <summary>Идти в точку. Если точка вне навигационной сетки, берётся ближайшая допустимая.</summary>
        public bool MoveTo(Vector3 destination)
        {
            if (IsWounded || IsDead || IsJammed) return false;
            if (!AgentReady) return false;
            if (NavMesh.SamplePosition(destination, out NavMeshHit hit, 6f, NavMesh.AllAreas))
            {
                agent.isStopped = false;
                return agent.SetDestination(hit.position);
            }
            return false;
        }

        /// <summary>Дошёл ли юнит до цели текущего пути.</summary>
        public bool HasArrived
        {
            get
            {
                if (!AgentReady) return true;
                if (agent.pathPending) return false;
                return agent.remainingDistance <= agent.stoppingDistance + 0.3f;
            }
        }

        public void Stop()
        {
            if (AgentReady)
            {
                agent.isStopped = true;
                agent.ResetPath();
            }
        }

        public bool IsEnemyOf(Unit other) => other != null && other.ownerId != ownerId;
    }
}
