using System.Collections.Generic;
using LineOfFire.Units;
using UnityEngine;
using UnityEngine.AI;

namespace LineOfFire.Combat
{
    /// <summary>Место, где один боец может встать за укрытием.</summary>
    public class CoverPoint
    {
        public Vector3 Position;
        public CoverObject Cover;
        public Unit Occupant;

        public bool IsFreeFor(Unit unit) => Occupant == null || Occupant == unit || !Occupant.IsAlive;
    }

    /// <summary>
    /// Все точки укрытий на карте. Генерируются один раз после постройки навигационной сетки:
    /// по периметру каждого укрытия, с шагом ~1.3 м и отступом от стенки.
    /// Каждую точку может занять только один боец.
    /// </summary>
    public static class CoverPoints
    {
        const float Spacing = 1.3f;
        const float Offset = 0.75f;

        static readonly List<CoverPoint> points = new List<CoverPoint>();

        public static IReadOnlyList<CoverPoint> All => points;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => points.Clear();

        public static void Generate(IEnumerable<CoverObject> covers)
        {
            points.Clear();
            foreach (CoverObject cover in covers) Add(cover);
        }

        /// <summary>Добавить точки вокруг нового укрытия (например, остова машины).</summary>
        public static void Add(CoverObject cover)
        {
            if (cover == null) return;
            Bounds b = cover.GetComponent<Collider>().bounds;
            float minX = b.min.x - Offset, maxX = b.max.x + Offset;
            float minZ = b.min.z - Offset, maxZ = b.max.z + Offset;

            // Обходим прямоугольник вокруг укрытия.
            AddEdge(cover, new Vector3(minX, 0f, minZ), new Vector3(maxX, 0f, minZ));
            AddEdge(cover, new Vector3(maxX, 0f, minZ), new Vector3(maxX, 0f, maxZ));
            AddEdge(cover, new Vector3(maxX, 0f, maxZ), new Vector3(minX, 0f, maxZ));
            AddEdge(cover, new Vector3(minX, 0f, maxZ), new Vector3(minX, 0f, minZ));
        }

        /// <summary>Точки внутри окопа — вдоль его оси, через 1.3 м.</summary>
        public static void AddTrench(CoverObject cover, Vector3 center, Vector3 axis, float length)
        {
            if (cover == null) return;
            int count = Mathf.Max(1, Mathf.FloorToInt((length - 1f) / Spacing));
            for (int i = 0; i < count; i++)
            {
                float t = (i - (count - 1) / 2f) * Spacing;
                Vector3 p = center + axis.normalized * t;
                if (!NavMesh.SamplePosition(p, out NavMeshHit hit, 0.7f, NavMesh.AllAreas)) continue;
                points.Add(new CoverPoint { Position = hit.position, Cover = cover });
            }
        }

        static void AddEdge(CoverObject cover, Vector3 from, Vector3 to)
        {
            float length = Vector3.Distance(from, to);
            int steps = Mathf.Max(1, Mathf.FloorToInt(length / Spacing));
            // Без последней точки: она станет первой на следующей стороне.
            for (int i = 0; i < steps; i++)
            {
                Vector3 p = Vector3.Lerp(from, to, i / (float)steps);
                if (!NavMesh.SamplePosition(p, out NavMeshHit hit, 0.7f, NavMesh.AllAreas)) continue;
                points.Add(new CoverPoint { Position = hit.position, Cover = cover });
            }
        }

        /// <summary>
        /// Лучшая свободная точка укрытия в радиусе от центра поиска.
        /// Чем сильнее защита от угрозы и чем ближе к центру и к бойцу, тем лучше.
        /// </summary>
        /// <param name="unit">Кто ищет укрытие.</param>
        /// <param name="around">Центр поиска (точка приказа или позиция бойца).</param>
        /// <param name="radius">Радиус поиска, м.</param>
        /// <param name="threat">Откуда ждём огня.</param>
        /// <param name="mustSee">Если задан — из точки должна быть прямая видимость на этот юнит.</param>
        public static CoverPoint FindBest(Unit unit, Vector3 around, float radius, Vector3 threat, Unit mustSee = null,
                                          System.Func<CoverPoint, bool> skip = null)
        {
            CoverPoint best = null;
            float bestScore = float.MinValue;
            float radiusSqr = radius * radius;
            Vector3 unitPos = unit.transform.position;

            foreach (CoverPoint p in points)
            {
                if (p.Cover == null || !p.IsFreeFor(unit)) continue;
                if (skip != null && skip(p)) continue;
                float d = (p.Position - around).sqrMagnitude;
                if (d > radiusSqr) continue;

                float protection = CoverObject.GetProtection(p.Position, threat);
                if (protection <= 0.01f) continue;

                float score = protection * 20f
                              - Mathf.Sqrt(d) * 0.6f
                              - Vector3.Distance(p.Position, unitPos) * 0.2f;
                if (score <= bestScore) continue;

                if (mustSee != null)
                {
                    Vector3 eye = p.Position + Vector3.up * unit.Definition.eyeHeight;
                    if (!LineOfSight.Check(eye, mustSee.EyePosition, null, LineOfSight.ContainerCollider(mustSee))) continue;
                }

                best = p;
                bestScore = score;
            }
            return best;
        }

        public static void Reserve(CoverPoint point, Unit unit)
        {
            Release(unit);
            point.Occupant = unit;
        }

        public static void Release(Unit unit)
        {
            foreach (CoverPoint p in points)
                if (p.Occupant == unit) p.Occupant = null;
        }
    }
}
