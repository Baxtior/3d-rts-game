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
            transparentCache.Clear();
            baseMaterial = null;
        }

        static readonly Dictionary<Color, Material> transparentCache = new Dictionary<Color, Material>();

        /// <summary>
        /// Полупрозрачный материал без освещения (круги точек, призрак постройки).
        /// Шейдер Sprites/Default работает и во встроенном пайплайне, и в URP.
        /// </summary>
        public static Material GetTransparent(Color color)
        {
            if (transparentCache.TryGetValue(color, out var m) && m != null) return m;
            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null) shader = Shader.Find("Unlit/Transparent");
            m = new Material(shader) { color = color };
            transparentCache[color] = m;
            return m;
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
