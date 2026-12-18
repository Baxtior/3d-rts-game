using LineOfFire.Units;
using UnityEngine;

namespace LineOfFire.Combat
{
    public enum CoverType
    {
        Light, // кусты, деревья, забор: -25% к шансу попадания
        Heavy, // мешки с песком, бетон, камни, дома: -55%
        Trench // окоп: -65% со всех сторон, если боец в нём
    }

    /// <summary>
    /// Вешается на объект окружения, за которым можно укрыться.
    /// Укрытие работает, только если оно находится между бойцом и стрелком.
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public class CoverObject : MonoBehaviour
    {
        public const float SearchRadius = 3f;
        static readonly Collider[] buffer = new Collider[16];

        [SerializeField] CoverType type = CoverType.Heavy;

        public CoverType Type => type;
        public float Protection => type == CoverType.Trench ? 0.65f : type == CoverType.Heavy ? 0.55f : 0.25f;

        public void SetType(CoverType coverType) => type = coverType;

        /// <summary>Насколько юнит защищён от стрелка, стоящего в точке shooterPosition.</summary>
        public static float GetProtection(Unit target, Vector3 shooterPosition) =>
            GetProtection(target.transform.position, shooterPosition);

        /// <summary>
        /// Насколько точка на земле защищена от стрелка, стоящего в точке shooterPosition.
        /// 0 — открыта, 0.55 — за тяжёлым укрытием.
        /// </summary>
        public static float GetProtection(Vector3 groundPosition, Vector3 shooterPosition)
        {
            Vector3 center = groundPosition + Vector3.up * 0.8f;
            Vector3 toShooter = shooterPosition - center;
            toShooter.y = 0f;
            if (toShooter.sqrMagnitude < 0.01f) return 0f;
            toShooter.Normalize();

            float best = 0f;
            int count = Physics.OverlapSphereNonAlloc(center, SearchRadius, buffer, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                var cover = buffer[i].GetComponent<CoverObject>();
                if (cover == null) continue;

                Vector3 toCover = buffer[i].ClosestPoint(center) - center;
                toCover.y = 0f;
                // Окоп защищает только тех, кто в нём (над его площадью), зато со всех сторон.
                if (cover.Type == CoverType.Trench)
                {
                    if (toCover.sqrMagnitude < 0.04f) best = Mathf.Max(best, cover.Protection);
                    continue;
                }
                // Боец вплотную или "внутри" коллайдера — укрытие засчитываем.
                if (toCover.sqrMagnitude < 0.0001f)
                {
                    best = Mathf.Max(best, cover.Protection);
                    continue;
                }
                // Укрытие должно быть со стороны стрелка (угол до ~60°).
                if (Vector3.Dot(toCover.normalized, toShooter) > 0.5f)
                    best = Mathf.Max(best, cover.Protection);
            }
            return best;
        }
    }
}
