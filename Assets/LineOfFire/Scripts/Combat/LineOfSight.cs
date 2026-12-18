using LineOfFire.Units;
using UnityEngine;

namespace LineOfFire.Combat
{
    /// <summary>
    /// Проверка прямой видимости "глаза в глаза" между двумя юнитами.
    /// Юниты обзор не закрывают (кроме построек базы), а дома, камни, деревья и высокие стены закрывают.
    /// Низкие укрытия (мешки с песком, стенка 1.2 м) обзор не закрывают — они снижают шанс попадания.
    /// </summary>
    public static class LineOfSight
    {
        static readonly RaycastHit[] hits = new RaycastHit[32];

        /// <summary>
        /// Видимость между юнитами. Стены здания, в котором сидит один из них, обзор не закрывают:
        /// бойцы смотрят и стреляют из окон.
        /// </summary>
        public static bool Check(Unit from, Unit to) =>
            Check(from.EyePosition, to.EyePosition, IgnoredCollider(from), IgnoredCollider(to));

        public static Collider ContainerCollider(Unit unit) =>
            unit != null && unit.Container != null ? unit.Container.BlockingCollider : null;

        /// <summary>Коллайдер, который не должен закрывать обзор этому юниту: здание, где он сидит, или сама постройка.</summary>
        static Collider IgnoredCollider(Unit unit)
        {
            if (unit == null) return null;
            if (unit.IsStructure) return unit.GetComponent<Collider>();
            return ContainerCollider(unit);
        }

        public static bool Check(Vector3 from, Vector3 to, Collider ignoreA = null, Collider ignoreB = null)
        {
            Vector3 dir = to - from;
            float distance = dir.magnitude;
            if (distance < 0.01f) return true;
            // Дымовая завеса закрывает обзор так же, как стена.
            if (global::LineOfFire.Abilities.SmokeCloud.Blocks(from, to)) return false;

            int count = Physics.RaycastNonAlloc(from, dir / distance, hits, distance, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Collider c = hits[i].collider;
                if (c == ignoreA || c == ignoreB) continue;
                // Солдаты и машины обзор не закрывают, постройки базы — закрывают, как дома.
                Unit u = c.GetComponentInParent<Unit>();
                if (u != null && !u.IsStructure) continue;
                return false;
            }
            return true;
        }
    }
}
