using UnityEngine;

namespace LineOfFire.Containers
{
    /// <summary>
    /// Здание, которое может занять пехота. Бойцы встают у стен на верхнем этаже и стреляют
    /// из окон: обзор из дома лучше, стены дают тяжёлое укрытие. Занять дом, где сидит враг, нельзя.
    /// </summary>
    [RequireComponent(typeof(BoxCollider))]
    public class GarrisonBuilding : UnitContainer
    {
        [SerializeField] string displayName = "Дом";
        [SerializeField] int capacity;

        BoxCollider box;

        public override string DisplayName => displayName;
        public override int Capacity
        {
            get
            {
                if (capacity <= 0 && box != null)
                {
                    // Примерно один боец на 14 м² площади, от 4 до 8. Считаем лениво:
                    // к этому моменту коллайдер уже на своём месте.
                    Vector3 size = box.bounds.size;
                    capacity = Mathf.Clamp(Mathf.RoundToInt(size.x * size.z / 14f), 4, 8);
                }
                return capacity;
            }
        }
        public override bool OccupantsCanShoot => true;
        public override bool OccupantsTargetable => true;
        public override bool HideOccupants => false;
        public override Collider BlockingCollider => box;

        protected override void Awake()
        {
            base.Awake();
            box = GetComponent<BoxCollider>();
        }

        public void SetName(string name) => displayName = name;

        /// <summary>Места у стен по периметру, на высоте верхнего этажа.</summary>
        protected override Vector3 SeatPosition(int index)
        {
            Bounds b = box.bounds;
            const float inset = 0.7f;
            float minX = b.min.x + inset, maxX = b.max.x - inset;
            float minZ = b.min.z + inset, maxZ = b.max.z - inset;
            float w = maxX - minX, d = maxZ - minZ;
            float perimeter = 2f * (w + d);

            // Пол верхнего этажа: глаза бойца примерно на 1.6 м ниже крыши.
            float floorY = b.min.y + Mathf.Max(0f, b.size.y - 3.2f);

            float t = (index + 0.5f) / Mathf.Max(1, Capacity) * perimeter;
            Vector3 p;
            if (t < w) p = new Vector3(minX + t, 0f, minZ);
            else if (t < w + d) p = new Vector3(maxX, 0f, minZ + (t - w));
            else if (t < 2f * w + d) p = new Vector3(maxX - (t - w - d), 0f, maxZ);
            else p = new Vector3(minX, 0f, maxZ - (t - 2f * w - d));
            p.y = floorY;
            return p;
        }
    }
}
