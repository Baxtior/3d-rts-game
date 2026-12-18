using System;
using System.Collections.Generic;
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

    /// <summary>
    /// Любой управляемый юнит: боец, машина. Движение, здоровье, видимость, выделение.
    /// У каждого юнита есть числовой Id — приказы ссылаются на юниты по Id,
    /// чтобы позже их можно было передавать по сети.
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    public class Unit : MonoBehaviour
    {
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
        Renderer[] renderers = Array.Empty<Renderer>();
        bool renderVisible = true;

        public int Id { get; private set; }
        public UnitDefinition Definition => definition;
        public string DisplayName => definition.displayName;
        public Faction Faction => faction;
        public int OwnerId => ownerId;
        public bool IsSelected { get; private set; }
        public bool IsAlive => Health > 0f;
        public bool IsArmored => definition.isArmored;
        public float Health { get; private set; }
        public float MaxHealth => definition.maxHealth;
        public float SightRange => definition.sightRange;
        public NavMeshAgent Agent => agent;
        public UnitCombat Combat => combat;
        public bool IsMoving => agent != null && agent.velocity.sqrMagnitude > 0.25f;

        /// <summary>Точка, откуда юнит смотрит и стреляет, и куда целятся в него.</summary>
        public Vector3 EyePosition => transform.position + Vector3.up * definition.eyeHeight;

        /// <summary>Событие: юнит получил урон (amount, attacker). Пригодится для подавления.</summary>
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

        public void TakeDamage(float amount, Unit attacker)
        {
            if (!IsAlive || amount <= 0f) return;
            Health = Mathf.Max(0f, Health - amount);
            Damaged?.Invoke(amount, attacker);
            if (Health <= 0f) Die();
        }

        void Die()
        {
            // Пока юнит просто исчезает. По плану (недели 5–6) боец сначала будет ранен,
            // и его сможет вынести медик.
            Died?.Invoke(this);
            Destroy(gameObject);
        }

        /// <summary>Идти в точку. Если точка вне навигационной сетки, берётся ближайшая допустимая.</summary>
        public bool MoveTo(Vector3 destination)
        {
            if (agent == null || !agent.isOnNavMesh) return false;
            if (NavMesh.SamplePosition(destination, out NavMeshHit hit, 6f, NavMesh.AllAreas))
            {
                agent.isStopped = false;
                return agent.SetDestination(hit.position);
            }
            return false;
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
