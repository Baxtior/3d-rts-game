using System.Collections.Generic;
using UnityEngine;

namespace LineOfFire.Core
{
    /// <summary>
    /// Цветные материалы-заглушки. Берёт шейдер по умолчанию текущего рендер-пайплайна
    /// (URP или встроенный), поэтому объекты не окрашиваются в розовый.
    /// </summary>
    public static class Materials
    {
        static readonly Dictionary<Color, Material> cache = new Dictionary<Color, Material>();
        static Material baseMaterial;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            cache.Clear();
            baseMaterial = null;
        }

        public static Material Get(Color color)
        {
            if (cache.TryGetValue(color, out var m) && m != null) return m;

            if (baseMaterial == null)
            {
                // Материал примитива = материал по умолчанию активного пайплайна.
                GameObject probe = GameObject.CreatePrimitive(PrimitiveType.Cube);
                baseMaterial = probe.GetComponent<Renderer>().sharedMaterial;
                // DestroyImmediate: иначе куб доживёт до конца кадра и попадёт в навигационную сетку.
                Object.DestroyImmediate(probe);
            }

            m = new Material(baseMaterial) { color = color };
            cache[color] = m;
            return m;
        }
    }
}
