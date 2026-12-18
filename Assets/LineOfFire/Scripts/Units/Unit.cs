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
    /// Любой управляемый юнит: боец, машина. Пока умеет только двигаться и показывать выделение.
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

        // Сброс статики, если в Unity выключена перезагрузка домена (Enter Play Mode Options).
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            nextId = 1;
            all.Clear();
            byId.Clear();
        }

        [SerializeField] string displayName = "Стрелок";
        [SerializeField] Faction faction = Faction.Aegis;
        [SerializeField] int ownerId;
        [SerializeField] GameObject selectionMarker;

        NavMeshAgent agent;

        public int Id { get; private set; }
        public string DisplayName => displayName;
        public Faction Faction => faction;
        public int OwnerId => ownerId;
        public bool IsSelected { get; private set; }
        public NavMeshAgent Agent => agent;

        public void Configure(string name, Faction unitFaction, int owner, GameObject marker)
        {
            displayName = name;
            faction = unitFaction;
            ownerId = owner;
            selectionMarker = marker;
            if (selectionMarker != null) selectionMarker.SetActive(IsSelected);
        }

        void Awake()
        {
            agent = GetComponent<NavMeshAgent>();
            Id = nextId++;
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
            if (selectionMarker != null) selectionMarker.SetActive(selected);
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
    }
}
