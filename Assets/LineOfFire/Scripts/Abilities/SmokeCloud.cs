using System.Collections.Generic;
using LineOfFire.Core;
using UnityEngine;

namespace LineOfFire.Abilities
{
    /// <summary>
    /// Дымовая завеса: шар дыма, сквозь который не проходит прямая видимость.
    /// Ни видеть, ни стрелять сквозь дым нельзя — под его прикрытием можно перебежать открытое место.
    /// Работает и на хосте, и на клиенте (у клиента от неё зависит туман войны).
    /// </summary>
    public class SmokeCloud : MonoBehaviour
    {
        const float GrowTime = 2f;
        const float FadeTime = 3f;
        /// <summary>Вплотную (ближе этого) дым не мешает видеть друг друга.</summary>
        const float CloseRange = 5f;

        static readonly List<SmokeCloud> clouds = new List<SmokeCloud>();

        float maxRadius;
        float startTime;
        float endTime;
        Transform[] puffs;
        Vector3[] puffOffsets;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => clouds.Clear();

        float Radius => maxRadius * Mathf.Clamp01((Time.time - startTime) / GrowTime);
        Vector3 Center => transform.position + Vector3.up * maxRadius * 0.4f;

        public static void Spawn(Vector3 position, float radius, float duration)
        {
            var go = new GameObject("Smoke");
            go.transform.position = position;
            var c = go.AddComponent<SmokeCloud>();
            c.maxRadius = radius;
            c.startTime = Time.time;
            c.endTime = Time.time + duration;
            c.BuildVisual();
        }

        void BuildVisual()
        {
            // Несколько полупрозрачных шаров — достаточно для заглушки. Разброс чисто визуальный.
            const int count = 6;
            puffs = new Transform[count];
            puffOffsets = new Vector3[count];
            Material mat = Materials.GetTransparent(new Color(0.75f, 0.75f, 0.72f, 0.35f));
            for (int i = 0; i < count; i++)
            {
                GameObject puff = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                puff.name = "Puff";
                Destroy(puff.GetComponent<Collider>());
                puff.transform.SetParent(transform, false);
                var r = puff.GetComponent<Renderer>();
                r.sharedMaterial = mat;
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                puffs[i] = puff.transform;
                Vector2 o = Random.insideUnitCircle * 0.5f;
                puffOffsets[i] = new Vector3(o.x, 0.3f + Random.value * 0.4f, o.y);
            }
        }

        void OnEnable() => clouds.Add(this);
        void OnDisable() => clouds.Remove(this);

        void Update()
        {
            if (Time.time >= endTime)
            {
                Destroy(gameObject);
                return;
            }
            float r = Radius;
            float fade = Mathf.Clamp01((endTime - Time.time) / FadeTime);
            for (int i = 0; i < puffs.Length; i++)
            {
                puffs[i].localPosition = puffOffsets[i] * r;
                puffs[i].localScale = Vector3.one * r * 1.4f * Mathf.Lerp(0.6f, 1f, fade);
            }
        }

        /// <summary>Закрывает ли дым линию между точками a и b.</summary>
        public static bool Blocks(Vector3 a, Vector3 b)
        {
            if (clouds.Count == 0) return false;
            Vector3 ab = b - a;
            float lengthSqr = ab.sqrMagnitude;
            if (lengthSqr < CloseRange * CloseRange) return false;
            foreach (SmokeCloud c in clouds)
            {
                if (Time.time > c.endTime - FadeTime * 0.5f) continue; // почти рассеялся
                float r = c.Radius * 0.85f;
                if (r <= 0.5f) continue;
                Vector3 center = c.Center;
                float t = Mathf.Clamp01(Vector3.Dot(center - a, ab) / lengthSqr);
                Vector3 closest = a + ab * t;
                if ((closest - center).sqrMagnitude <= r * r) return true;
            }
            return false;
        }
    }
}
