using LineOfFire.Base;
using LineOfFire.Units;
using UnityEngine;

namespace LineOfFire.Economy
{
    /// <summary>
    /// Грузовик снабжения: сам ездит по кругу склад → штаб и привозит топливо.
    /// Приказ игрока "двигаться" прерывает цикл; по прибытии грузовик возвращается к работе.
    /// </summary>
    [RequireComponent(typeof(Unit))]
    public class SupplyTruck : MonoBehaviour
    {
        public const float Cargo = 50f;
        const float LoadSeconds = 3f;
        const float UnloadSeconds = 2f;
        const float ArriveDistance = 5f;
        const float RepathInterval = 2f;

        public enum State { Idle, ToDepot, Loading, ToBase, Unloading }

        Unit self;
        float timer;
        float repathTimer;
        SupplyDepot depot;
        Unit hq;

        public State Current { get; private set; } = State.Idle;
        public bool Loaded { get; private set; }

        void Awake() => self = GetComponent<Unit>();

        void Update()
        {
            if (!global::LineOfFire.Network.NetSession.IsSimulating) return;
            if (!self.IsAlive) return;
            // Игрок ведёт грузовик сам — ждём, пока доедет.
            if (self.Brain != null && self.Brain.CurrentActivity == UnitBrain.Activity.MovingByOrder) return;

            float dt = Time.deltaTime;
            repathTimer -= dt;

            switch (Current)
            {
                case State.Idle:
                    hq = StructureUtil.FindHeadquarters(self.OwnerId);
                    if (hq == null) return;
                    if (Loaded) GoToBase();
                    else GoToDepot();
                    break;

                case State.ToDepot:
                    if (depot == null) { Current = State.Idle; return; }
                    if (StructureUtil.DistanceTo(depot.Collider, transform.position) <= ArriveDistance)
                    {
                        self.Stop();
                        Current = State.Loading;
                        timer = LoadSeconds;
                    }
                    else if (repathTimer <= 0f || self.HasArrived)
                    {
                        repathTimer = RepathInterval;
                        self.MoveTo(StructureUtil.ExitPoint(depot.Collider, transform.position, 1.5f));
                    }
                    break;

                case State.Loading:
                    timer -= dt;
                    if (timer <= 0f)
                    {
                        Loaded = true;
                        GoToBase();
                    }
                    break;

                case State.ToBase:
                    if (hq == null || !hq.IsAlive) { Current = State.Idle; return; }
                    Collider hqCollider = hq.GetComponent<Collider>();
                    if (StructureUtil.DistanceTo(hqCollider, transform.position) <= ArriveDistance)
                    {
                        self.Stop();
                        Current = State.Unloading;
                        timer = UnloadSeconds;
                    }
                    else if (repathTimer <= 0f || self.HasArrived)
                    {
                        repathTimer = RepathInterval;
                        self.MoveTo(StructureUtil.ExitPoint(hq, transform.position, 1.5f));
                    }
                    break;

                case State.Unloading:
                    timer -= dt;
                    if (timer <= 0f)
                    {
                        PlayerEconomy.AddFuel(self.OwnerId, Cargo);
                        Loaded = false;
                        Current = State.Idle;
                    }
                    break;
            }
        }

        void GoToDepot()
        {
            depot = SupplyDepot.Nearest(transform.position);
            if (depot == null) return;
            Current = State.ToDepot;
            repathTimer = 0f;
        }

        void GoToBase()
        {
            Current = State.ToBase;
            repathTimer = 0f;
        }

        public string StatusText()
        {
            switch (Current)
            {
                case State.ToDepot: return "едет на склад";
                case State.Loading: return "загрузка";
                case State.ToBase: return "везёт топливо";
                case State.Unloading: return "разгрузка";
                default: return "ждёт";
            }
        }
    }
}
