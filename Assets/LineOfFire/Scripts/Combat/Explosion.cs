using LineOfFire.Core;
using UnityEngine;

namespace LineOfFire.Combat
{
    /// <summary>
    /// Вспышка взрыва: шар быстро растёт и гаснет. Чисто визуальный эффект,
    /// поэтому его рисуют и хост, и клиент сетевой игры, каждый у себя.
    /// </summary>
    public class Explosion : MonoBehaviour
    {
        const float Duration = 0.45f;
        float age;
        float size;
        Renderer rend;

        public static void Spawn(Vector3 position, float size)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            go.name = "Explosion";
            Destroy(go.GetComponent<Collider>());
            go.transform.position = position;
            go.transform.localScale = Vector3.one * 0.2f;
            var e = go.AddComponent<Explosion>();
            e.size = size;
            e.rend = go.GetComponent<Renderer>();
            e.rend.sharedMaterial = Materials.GetTransparent(new Color(1f, 0.6f, 0.2f, 0.8f));
            e.rend.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        void Update()
        {
            age += Time.deltaTime;
            float t = age / Duration;
            if (t >= 1f)
            {
                Destroy(gameObject);
                return;
            }
            transform.localScale = Vector3.one * Mathf.Lerp(0.2f, size, Mathf.Sqrt(t));
        }
    }
}
