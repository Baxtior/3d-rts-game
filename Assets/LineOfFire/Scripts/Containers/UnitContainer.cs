using System.Collections.Generic;
using LineOfFire.Units;
using UnityEngine;
using UnityEngine.AI;

namespace LineOfFire.Containers
{
    /// <summary>
    /// То, во что может зайти пехота: здание (гарнизон) или машина (десант).
    /// Общая логика: вместимость, владелец, вход, выход, точки входа.
    /// </summary>
    public abstract class UnitContainer : MonoBehaviour
    {
        static int nextId = 1;
        static readonly List<UnitContainer> all = new List<UnitContainer>();
        static readonly Dictionary<int, UnitContainer> byId = new Dictionary<int, UnitContainer>();

        public static IReadOnlyList<UnitContainer> All => all;
        public static bool TryGet(int id, out UnitContainer c) => byId.TryGetValue(id, out c);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            nextId = 1;
            all.Clear();
            byId.Clear();
        }

        protected readonly List<Unit> occupants = new List<Unit>();

        public int Id { get; private set; }
        public IReadOnlyList<Unit> Occupants => occupants;
        public int Count => occupants.Count;

        public abstract string DisplayName { get; }
        public abstract int Capacity { get; }
        /// <summary>Могут ли сидящие внутри стрелять (из окон — да, из десантного отделения — нет).</summary>
        public abstract bool OccupantsCanShoot { get; }
        /// <summary>Можно ли стрелять по сидящим внутри.</summary>
        public abstract bool OccupantsTargetable { get; }
        /// <summary>Прятать ли модели сидящих.</summary>
        public abstract bool HideOccupants { get; }
        /// <summary>Коллайдер, который не должен закрывать обзор сидящим внутри.</summary>
        public abstract Collider BlockingCollider { get; }
        /// <summary>На каком расстоянии от стенки можно войти, м.</summary>
        public virtual float EnterDistance => 2f;
        /// <summary>Владелец: для здания — тот, чьи бойцы внутри, иначе -1.</summary>
        public virtual int OwnerId => occupants.Count > 0 ? occupants[0].OwnerId : -1;
        public virtual bool IsAvailable => true;

        protected virtual void Awake()
        {
            Id = nextId++;
        }

        protected virtual void OnEnable()
        {
            all.Add(this);
            byId[Id] = this;
        }

        protected virtual void OnDisable()
        {
            all.Remove(this);
            byId.Remove(Id);
        }

        public virtual bool CanEnter(Unit unit)
        {
            if (unit == null || !unit.IsAlive || unit.IsInside || unit.Definition.isVehicle) return false;
            if (!IsAvailable || occupants.Count >= Capacity) return false;
            return OwnerId < 0 || OwnerId == unit.OwnerId;
        }

        public bool TryEnter(Unit unit)
        {
            if (!CanEnter(unit)) return false;
            occupants.Add(unit);
            unit.EnterContainer(this, SeatPosition(occupants.Count - 1), SeatParent, HideOccupants);
            OnOccupantsChanged();
            return true;
        }

        /// <summary>Расстояние от точки до стенки контейнера.</summary>
        public float DistanceTo(Vector3 point)
        {
            Collider c = BlockingCollider;
            if (c == null) return Vector3.Distance(point, transform.position);
            Vector3 closest = c.ClosestPoint(point);
            closest.y = point.y;
            return Vector3.Distance(point, closest);
        }

        /// <summary>Точка снаружи у стенки, ближайшая к from, на навигационной сетке.</summary>
        public Vector3 EntrancePoint(Vector3 from)
        {
            Collider c = BlockingCollider;
            Vector3 center = c != null ? c.bounds.center : transform.position;
            Vector3 closest = c != null ? c.ClosestPoint(from) : transform.position;
            Vector3 outward = closest - center;
            outward.y = 0f;
            if (outward.sqrMagnitude < 0.01f) outward = from - center;
            outward.y = 0f;
            outward = outward.sqrMagnitude > 0.01f ? outward.normalized : Vector3.back;

            Vector3 p = new Vector3(closest.x, 0f, closest.z) + outward * 1.2f;
            if (NavMesh.SamplePosition(p, out NavMeshHit hit, 4f, NavMesh.AllAreas)) return hit.position;
            return p;
        }

        public void Exit(Unit unit, Vector3 towards)
        {
            int index = occupants.IndexOf(unit);
            if (index < 0) return;
            occupants.RemoveAt(index);

            Vector3 exit = EntrancePoint(towards);
            // Разводим вышедших, чтобы не встали в одну точку.
            float angle = index * 137.5f * Mathf.Deg2Rad;
            exit += new Vector3(Mathf.Cos(angle), 0f, Mathf.Sin(angle)) * (0.6f + 0.3f * (index % 3));
            if (NavMesh.SamplePosition(exit, out NavMeshHit hit, 3f, NavMesh.AllAreas)) exit = hit.position;

            unit.ExitContainer(exit);
            OnOccupantsChanged();
        }

        public void ExitAll(Vector3 towards)
        {
            for (int i = occupants.Count - 1; i >= 0; i--)
                Exit(occupants[i], towards);
        }

        protected virtual void Update()
        {
            for (int i = occupants.Count - 1; i >= 0; i--)
            {
                Unit u = occupants[i];
                if (u == null || u.IsDead)
                {
                    occupants.RemoveAt(i);
                    OnOccupantsChanged();
                }
                else if (u.IsWounded)
                {
                    // Раненого выносят наружу, чтобы до него мог добраться медик.
                    Vector3 away = u.transform.position + (u.transform.position - transform.position);
                    Exit(u, away);
                }
            }
        }

        protected abstract Vector3 SeatPosition(int index);
        protected virtual Transform SeatParent => transform;
        protected virtual void OnOccupantsChanged() { }
    }
}
