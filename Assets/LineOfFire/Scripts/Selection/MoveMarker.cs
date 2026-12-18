using LineOfFire.Core;
using UnityEngine;

namespace LineOfFire.Selection
{
    /// <summary>Короткая анимация на земле в точке приказа.</summary>
    public class MoveMarker : MonoBehaviour
    {
        const float Lifetime = 0.6f;
        float age;
        Vector3 startScale;

        public static void Spawn(Vector3 position, Color color)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            go.name = "MoveMarker";
            DestroyImmediate(go.GetComponent<Collider>());
            go.transform.position = position + Vector3.up * 0.05f;
            go.transform.localScale = new Vector3(2.5f, 0.02f, 2.5f);
            go.GetComponent<Renderer>().sharedMaterial = Materials.Get(color);
            go.AddComponent<MoveMarker>();
        }

        void Start() => startScale = transform.localScale;

        void Update()
        {
            age += Time.deltaTime;
            float t = age / Lifetime;
            if (t >= 1f)
            {
                Destroy(gameObject);
                return;
            }
            float s = Mathf.Lerp(1f, 0.2f, t);
            transform.localScale = new Vector3(startScale.x * s, startScale.y, startScale.z * s);
        }
    }
}
