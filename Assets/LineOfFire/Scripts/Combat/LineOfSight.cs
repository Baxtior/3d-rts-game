using LineOfFire.Units;
using UnityEngine;

namespace LineOfFire.Combat
{
    /// <summary>
    /// Проверка прямой видимости "глаза в глаза" между двумя юнитами.
    /// Юниты обзор не закрывают, а дома, камни, деревья и высокие стены закрывают.
    /// Низкие укрытия (мешки с песком, стенка 1.2 м) обзор не закрывают — они снижают шанс попадания.
    /// </summary>
    public static class LineOfSight
    {
        static readonly RaycastHit[] hits = new RaycastHit[32];

        public static bool Check(Unit from, Unit to) => Check(from.EyePosition, to.EyePosition);

        public static bool Check(Vector3 from, Vector3 to)
        {
            Vector3 dir = to - from;
            float distance = dir.magnitude;
            if (distance < 0.01f) return true;

            int count = Physics.RaycastNonAlloc(from, dir / distance, hits, distance, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                if (hits[i].collider.GetComponentInParent<Unit>() != null) continue;
                return false;
            }
            return true;
        }
    }
}
