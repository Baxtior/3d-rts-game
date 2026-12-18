using LineOfFire.Units;
using UnityEngine;

namespace LineOfFire.Containers
{
    /// <summary>
    /// Десантное отделение машины. Пехота внутри защищена и не стреляет.
    /// Если машину уничтожат, десант выбрасывает наружу с потерями.
    /// </summary>
    [RequireComponent(typeof(Unit))]
    public class VehicleTransport : UnitContainer
    {
        public const float EjectDamage = 40f;

        [SerializeField] int capacity = 6;

        Unit vehicle;
        Collider vehicleCollider;

        public override string DisplayName => vehicle != null ? vehicle.DisplayName : "Машина";
        public override int Capacity => capacity;
        public override bool OccupantsCanShoot => false;
        public override bool OccupantsTargetable => false;
        public override bool HideOccupants => true;
        public override Collider BlockingCollider => vehicleCollider;
        public override float EnterDistance => 3.5f;
        public override int OwnerId => vehicle != null ? vehicle.OwnerId : -1;
        public override bool IsAvailable => vehicle != null && vehicle.IsAlive;
        public Unit Vehicle => vehicle;

        public void SetCapacity(int value) => capacity = value;

        protected override void Awake()
        {
            base.Awake();
            vehicle = GetComponent<Unit>();
            vehicleCollider = GetComponent<Collider>();
        }

        protected override Vector3 SeatPosition(int index) => transform.position + Vector3.up * 1f;

        /// <summary>Высадка: за кормой машины.</summary>
        public void Unload() => ExitAll(transform.position - transform.forward * 6f);

        /// <summary>Машина уничтожена: десант выпрыгивает и получает урон.</summary>
        public void EjectAll(Unit killer)
        {
            var list = new System.Collections.Generic.List<Unit>(occupants);
            ExitAll(transform.position - transform.forward * 6f);
            foreach (Unit u in list)
                if (u != null) u.TakeDamage(EjectDamage, killer);
        }
    }
}
