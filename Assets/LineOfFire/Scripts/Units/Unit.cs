using System;
using System.Collections.Generic;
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

        static int nextId = 1;
        static readonly List<Unit> all = new List<Unit>();
        static readonly Dictionary<int, Unit> byId = new Dictionary<int, Unit>();

        public static IReadOnlyList<Unit> All => all;

        public static bool TryGet(int id, out Unit unit) => byId.TryGetValue(id, out unit);

        /// <summary>Вызывается при гибели любого юнита (для счёта, звука, ИИ).</summary>
        public static event Action<Unit> Died;

        // Сброс статики, если в Unity выключена перезагрузка домена (Enter Play Mode Options).
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            nextId = 1;
            all.Clear();
            byId.Clear();
            Died = null;
        }

        [SerializeField] UnitDefinition definition = new UnitDefinition();
        [SerializeField] Faction faction = Faction.Aegis;
        [SerializeField] int ownerId;
        [SerializeField] GameObject selectionMarker;

        NavMeshAgent agent;
        UnitCombat combat;
        UnitBrain brain;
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
        public float Health { get; private set; }
        public float MaxHealth => definition.maxHealth;
        public float SightRange => definition.sightRange;

        /// <summary>Подавление 0..100.</summary>
        public float Suppression { get; private set; }
        public SuppressionState SuppressionState =>
            Suppression >= SuppressedThreshold ? SuppressionState.Suppressed :
            Suppression >= PinnedThreshold ? SuppressionState.Pinned : SuppressionState.Normal;

        public NavMeshAgent Agent => agent;
        public UnitCombat Combat => combat;
        public UnitBrain Brain => brain;
        public bool IsMoving => agent != null && agent.velocity.sqrMagnitude > 0.25f;

        /// <summary>Последний, кто по нам стрелял, и когда.</summary>
        public Unit LastAttacker { get; private set; }
        public float LastAttackedTime { get; private set; } = -100f;

        /// <summary>Точка, откуда юнит смотрит и стреляет, и куда целятся в него.</summary>
        public Vector3 EyePosition => transform.position + Vector3.up * EyeHeight;

        float EyeHeight => SuppressionState == SuppressionState.Suppressed ? 0.6f : definition.eyeHeight;

        /// <summary>Событие: юнит получил урон (amount, attacker).</summary>
        public event Action<float, Unit> Damaged;

        public void Configure(UnitDefinition def, Faction unitFaction, int owner, GameObject marker)
        {
            definition = def;
            faction = unitFaction;
            ownerId = owner;
            selectionMarker = marker;
            Health = def.maxHealth;

            agent.radius = def.radius;
            agent.height = def.height;
            agent.speed = def.speed;
            agent.acceleration = def.isVehicle ? 6f : 20f;
            agent.angularSpeed = def.isVehicle ? 120f : 720f;
            agent.stoppingDistance = 0.2f;
            agent.avoidancePriority = def.isVehicle ? 30 : 50;

            combat = GetComponent<UnitCombat>();
            if (combat == null) combat = gameObject.AddComponent<UnitCombat>();
            combat.Configure(def.weapon);

            brain = GetComponent<UnitBrain>();
            if (brain == null) brain = gameObject.AddComponent<UnitBrain>();

            body = transform.Find("Body");
            if (body != null)
            {
                bodyPosition = body.localPosition;
                bodyRotation = body.localRotation;
                bodyScale = body.localScale;
            }

            // Только меши: трассеры (LineRenderer) управляются стрельбой сами.
            renderers = GetComponentsInChildren<MeshRenderer>(true);
            if (selectionMarker != null) selectionMarker.SetActive(IsSelected);
        }

        void Awake()
        {
            agent = GetComponent<NavMeshAgent>();
            Id = nextId++;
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

            if (IsWounded)
            {
                BleedOutRemaining -= dt;
                if (BleedOutRemaining <= 0f) Die();
                return;
            }
            if (IsDead) return;

            if (Suppression > 0f && Time.time - lastSuppressedTime > SuppressionDecayDelay)
                Suppression = Mathf.Max(0f, Suppression - SuppressionDecayPerSecond * dt);

            agent.speed = definition.speed * SpeedFactor;
            UpdatePose();
        }

        /// <summary>Множитель скорости от подавления.</summary>
        public float SpeedFactor
        {
            get
            {
                if (definition.isVehicle) return 1f;
                switch (SuppressionState)
                {
                    case SuppressionState.Suppressed: return 0.3f;
                    case SuppressionState.Pinned: return 0.6f;
                    default: return 1f;
                }
            }
        }

        /// <summary>Множитель точности от подавления.</summary>
        public float AccuracyFactor
        {
            get
            {
                switch (SuppressionState)
                {
                    case SuppressionState.Suppressed: return 0.25f;
                    case SuppressionState.Pinned: return 0.6f;
                    default: return 1f;
                }
            }
        }

        // ---------- Подавление ----------

        public void AddSuppression(float amount, Unit attacker)
        {
            if (!IsAlive || definition.isVehicle || amount <= 0f) return;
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
            Health = Mathf.Max(0f, Health - amount);
            if (attacker != null)
            {
                LastAttacker = attacker;
                LastAttackedTime = Time.time;
            }
            Damaged?.Invoke(amount, attacker);
            if (Health > 0f) return;

            // Пехота сначала ранена (один раз за бой), техника уничтожается сразу.
            if (!definition.isVehicle && !hasBeenWounded && SimRandom.Chance(WoundChance)) BecomeWounded();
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
            if (body != null)
            {
                // Лежит на земле.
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
            if (body != null)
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
            Died?.Invoke(this);
            Destroy(gameObject);
        }

        /// <summary>Подавленный боец пригибается к земле.</summary>
        void UpdatePose()
        {
            if (body == null || definition.isVehicle) return;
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
            foreach (var r in renderers)
            {
                if (r == null) continue;
                if (selectionMarker != null && r.gameObject == selectionMarker) continue;
                r.enabled = visible;
            }
            if (selectionMarker != null) selectionMarker.SetActive(IsSelected && visible);
        }

        public bool RenderVisible => renderVisible;

        // ---------- Движение ----------

        /// <summary>Идти в точку. Если точка вне навигационной сетки, берётся ближайшая допустимая.</summary>
        public bool MoveTo(Vector3 destination)
        {
            if (IsWounded || IsDead) return false;
            if (agent == null || !agent.isOnNavMesh) return false;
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
                if (agent == null || !agent.isOnNavMesh) return true;
                if (agent.pathPending) return false;
                return agent.remainingDistance <= agent.stoppingDistance + 0.3f;
            }
        }

        public void Stop()
        {
            if (agent != null && agent.isOnNavMesh)
            {
                agent.isStopped = true;
                agent.ResetPath();
            }
        }

        public bool IsEnemyOf(Unit other) => other != null && other.ownerId != ownerId;
    }
}
