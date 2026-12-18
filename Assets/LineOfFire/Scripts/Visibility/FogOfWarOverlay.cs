using LineOfFire.Units;
using UnityEngine;

namespace LineOfFire.Visibility
{
    /// <summary>
    /// Затемнение карты для локального игрока. Полупрозрачная текстура над землёй:
    /// неразведанное — тёмное, разведанное — полутёмное, видимое сейчас — прозрачное.
    /// Это только картинка: что реально видно, решает VisibilitySystem (с учётом препятствий),
    /// а здесь для простоты рисуются круги обзора.
    /// </summary>
    public class FogOfWarOverlay : MonoBehaviour
    {
        const float UpdateInterval = 0.2f;
        const float UnexploredAlpha = 0.82f;
        const float ExploredAlpha = 0.5f;

        [SerializeField] int resolution = 192;
        [SerializeField] float height = 0.15f;

        int localPlayerId;
        float mapHalfSize;
        Texture2D texture;
        Color32[] pixels;
        bool[] explored;
        float timer;

        public void Init(int localPlayer, float halfSize)
        {
            localPlayerId = localPlayer;
            mapHalfSize = halfSize;
            Build();
        }

        void Build()
        {
            texture = new Texture2D(resolution, resolution, TextureFormat.RGBA32, false)
            {
                wrapMode = TextureWrapMode.Clamp,
                filterMode = FilterMode.Bilinear
            };
            pixels = new Color32[resolution * resolution];
            explored = new bool[resolution * resolution];

            GameObject quad = GameObject.CreatePrimitive(PrimitiveType.Quad);
            quad.name = "FogOfWar";
            // Без коллайдера: иначе туман перехватывал бы клики и закрывал обзор.
            DestroyImmediate(quad.GetComponent<Collider>());
            quad.transform.SetParent(transform, false);
            quad.transform.position = new Vector3(0f, height, 0f);
            quad.transform.rotation = Quaternion.Euler(90f, 0f, 0f);
            quad.transform.localScale = new Vector3(mapHalfSize * 2f, mapHalfSize * 2f, 1f);

            Shader shader = Shader.Find("Sprites/Default");
            if (shader == null) shader = Shader.Find("Unlit/Transparent");
            var renderer = quad.GetComponent<MeshRenderer>();
            renderer.sharedMaterial = new Material(shader) { mainTexture = texture };
            renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            renderer.receiveShadows = false;

            Redraw();
        }

        void Update()
        {
            if (texture == null) return;
            timer -= Time.deltaTime;
            if (timer > 0f) return;
            timer = UpdateInterval;
            Redraw();
        }

        bool[] visibleNow;

        /// <summary>
        /// Перерисовка тумана. Раньше для каждого пикселя перебирались все юниты
        /// (128×128 пикселей × 100 юнитов = 1,6 млн проверок раз в 0,2 с) — отсюда были рывки картинки.
        /// Теперь каждый юнит "закрашивает" только квадрат вокруг себя.
        /// </summary>
        /// <summary>Открыть на текстуре тумана круг радиусом r вокруг точки p.</summary>
        void Stamp(Vector3 p, float r, float cell)
        {
            float r2 = r * r;
            // Квадрат пикселей, в который попадает круг обзора.
            int x0 = Mathf.Max(0, Mathf.FloorToInt((p.x - r + mapHalfSize) / cell));
            int x1 = Mathf.Min(resolution - 1, Mathf.FloorToInt((p.x + r + mapHalfSize) / cell));
            int y0 = Mathf.Max(0, Mathf.FloorToInt((p.z - r + mapHalfSize) / cell));
            int y1 = Mathf.Min(resolution - 1, Mathf.FloorToInt((p.z + r + mapHalfSize) / cell));

            for (int y = y0; y <= y1; y++)
            {
                // Quad повёрнут на 90° по X: строка текстуры y соответствует мировой оси Z.
                float dz = p.z - (-mapHalfSize + (y + 0.5f) * cell);
                float dz2 = dz * dz;
                int row = y * resolution;
                for (int x = x0; x <= x1; x++)
                {
                    float dx = p.x - (-mapHalfSize + (x + 0.5f) * cell);
                    if (dx * dx + dz2 <= r2) visibleNow[row + x] = true;
                }
            }
        }

        void Redraw()
        {
            int n = resolution * resolution;
            if (visibleNow == null || visibleNow.Length != n) visibleNow = new bool[n];
            System.Array.Clear(visibleNow, 0, n);

            float cell = mapHalfSize * 2f / resolution;
            var units = Unit.All;
            for (int u = 0; u < units.Count; u++)
            {
                Unit unit = units[u];
                if (unit.OwnerId != localPlayerId || !unit.IsAlive) continue;
                Stamp(unit.transform.position, unit.SightRange, cell);
            }
            foreach (var zone in global::LineOfFire.Abilities.RevealZone.All)
                if (zone.Owner == localPlayerId) Stamp(zone.Center, zone.Radius, cell);

            for (int i = 0; i < n; i++)
            {
                bool visible = visibleNow[i];
                if (visible) explored[i] = true;
                float alpha = visible ? 0f : explored[i] ? ExploredAlpha : UnexploredAlpha;
                pixels[i] = new Color32(8, 10, 14, (byte)(alpha * 255f));
            }

            texture.SetPixels32(pixels);
            texture.Apply(false);
        }
    }
}
