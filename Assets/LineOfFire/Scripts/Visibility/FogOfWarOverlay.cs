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

        [SerializeField] int resolution = 128;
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

        void Redraw()
        {
            float cell = mapHalfSize * 2f / resolution;
            var units = Unit.All;

            for (int y = 0; y < resolution; y++)
            {
                // Quad повёрнут на 90° по X: строка текстуры y соответствует мировой оси Z.
                float wz = -mapHalfSize + (y + 0.5f) * cell;
                for (int x = 0; x < resolution; x++)
                {
                    float wx = -mapHalfSize + (x + 0.5f) * cell;
                    int i = y * resolution + x;

                    bool visible = false;
                    for (int u = 0; u < units.Count; u++)
                    {
                        Unit unit = units[u];
                        if (unit.OwnerId != localPlayerId || !unit.IsAlive) continue;
                        Vector3 p = unit.transform.position;
                        float dx = p.x - wx, dz = p.z - wz;
                        if (dx * dx + dz * dz <= unit.SightRange * unit.SightRange)
                        {
                            visible = true;
                            break;
                        }
                    }

                    if (visible) explored[i] = true;
                    float alpha = visible ? 0f : explored[i] ? ExploredAlpha : UnexploredAlpha;
                    pixels[i] = new Color32(8, 10, 14, (byte)(alpha * 255f));
                }
            }

            texture.SetPixels32(pixels);
            texture.Apply(false);
        }
    }
}
