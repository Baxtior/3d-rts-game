using System.Collections.Generic;
using UnityEngine;

namespace LineOfFire.Commands
{
    /// <summary>
    /// Расчёт точек построения для группы юнитов. Чистая математика без MonoBehaviour,
    /// поэтому её легко покрыть тестами.
    /// </summary>
    public static class Formation
    {
        /// <summary>
        /// Построение "коробкой": ряды поперёк направления движения, первый ряд впереди.
        /// </summary>
        /// <param name="center">Точка, куда кликнул игрок (центр построения).</param>
        /// <param name="facing">Направление, куда смотрит строй.</param>
        /// <param name="count">Число юнитов.</param>
        /// <param name="spacing">Расстояние между соседями, м.</param>
        public static List<Vector3> Box(Vector3 center, Vector3 facing, int count, float spacing)
        {
            var slots = new List<Vector3>(count);
            if (count <= 0) return slots;

            facing.y = 0f;
            if (facing.sqrMagnitude < 0.0001f) facing = Vector3.forward;
            facing.Normalize();
            // Вектор "вправо" относительно направления строя.
            var right = new Vector3(facing.z, 0f, -facing.x);

            // Строй шире, чем глубже: так отделение лучше занимает рубеж.
            int columns = Mathf.CeilToInt(Mathf.Sqrt(count * 2f));
            columns = Mathf.Clamp(columns, 1, count);
            int rows = Mathf.CeilToInt(count / (float)columns);

            for (int i = 0; i < count; i++)
            {
                int row = i / columns;
                int col = i % columns;
                int inThisRow = row == rows - 1 ? count - row * columns : columns;

                float x = (col - (inThisRow - 1) / 2f) * spacing;
                float z = -(row - (rows - 1) / 2f) * spacing;
                slots.Add(center + right * x + facing * z);
            }
            return slots;
        }

        /// <summary>
        /// Жадно раздаёт точки юнитам: каждому — ближайшую свободную.
        /// Возвращает массив, где result[i] — индекс точки для positions[i].
        /// Не идеально (идеал — венгерский алгоритм), но для 5–30 юнитов почти без пересечений путей.
        /// </summary>
        public static int[] AssignSlots(IReadOnlyList<Vector3> positions, IReadOnlyList<Vector3> slots)
        {
            int n = positions.Count;
            var result = new int[n];
            var slotTaken = new bool[slots.Count];
            var unitDone = new bool[n];

            for (int step = 0; step < n; step++)
            {
                float best = float.MaxValue;
                int bestUnit = -1, bestSlot = -1;
                for (int u = 0; u < n; u++)
                {
                    if (unitDone[u]) continue;
                    for (int s = 0; s < slots.Count; s++)
                    {
                        if (slotTaken[s]) continue;
                        float d = (positions[u] - slots[s]).sqrMagnitude;
                        if (d < best)
                        {
                            best = d;
                            bestUnit = u;
                            bestSlot = s;
                        }
                    }
                }
                if (bestUnit < 0) break;
                unitDone[bestUnit] = true;
                slotTaken[bestSlot] = true;
                result[bestUnit] = bestSlot;
            }
            return result;
        }
    }
}
