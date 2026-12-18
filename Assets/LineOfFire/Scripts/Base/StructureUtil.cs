using LineOfFire.Units;
using UnityEngine;
using UnityEngine.AI;

namespace LineOfFire.Base
{
    public static class StructureUtil
    {
        /// <summary>Точка снаружи постройки (или объекта) на стороне towards, на навигационной сетке.</summary>
        public static Vector3 ExitPoint(Collider collider, Vector3 towards, float margin = 2.5f)
        {
            Vector3 center = collider.bounds.center;
            Vector3 dir = towards - center;
            dir.y = 0f;
            if (dir.sqrMagnitude < 0.01f) dir = Vector3.back;
            dir.Normalize();

            // Луч из-за пределов коллайдера к центру: точка входа — ближайшая стенка в нужную сторону.
            float far = collider.bounds.extents.magnitude + 5f;
            Vector3 outside = new Vector3(center.x, 0.5f, center.z) + dir * far;
            Vector3 edge = collider.ClosestPoint(outside);
            Vector3 p = new Vector3(edge.x, 0f, edge.z) + dir * margin;
            if (NavMesh.SamplePosition(p, out NavMeshHit hit, 6f, NavMesh.AllAreas)) return hit.position;
            return p;
        }

        public static Vector3 ExitPoint(Unit structure, Vector3 towards, float margin = 2.5f)
        {
            Collider c = structure.GetComponent<Collider>();
            return c != null ? ExitPoint(c, towards, margin) : structure.transform.position;
        }

        /// <summary>Расстояние от точки до стенки постройки по горизонтали.</summary>
        public static float DistanceTo(Collider collider, Vector3 point)
        {
            Vector3 q = collider.ClosestPoint(new Vector3(point.x, collider.bounds.center.y, point.z));
            q.y = point.y;
            return Vector3.Distance(q, point);
        }

        /// <summary>Готовый штаб игрока (или null).</summary>
        public static Unit FindHeadquarters(int playerId)
        {
            foreach (Unit u in Unit.All)
                if (u.OwnerId == playerId && u.IsAlive && u.IsConstructed && u.Definition.key == "hq") return u;
            return null;
        }
    }
}
