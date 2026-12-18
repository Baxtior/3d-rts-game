using System.Collections.Generic;
using LineOfFire.Core;
using UnityEngine;

namespace LineOfFire.Units
{
    /// <summary>
    /// Модель вертолёта ("Military Helicopter Blackhawk Gameready" by Vavtrudner, CC-BY-4.0).
    /// В файле один цельный меш, поэтому при первом обращении он запекается в шаблон:
    /// поворот носом вдоль +Z, реальный размер (фюзеляж около 15 м), центр фюзеляжа в нуле.
    /// Лопасти несущего винта из меша вырезаются и заменяются своими, которые крутит (хвостовой винт — из модели, неподвижный)
    /// <see cref="HelicopterAnimator"/>. Если модель не загрузилась, возвращается null.
    /// </summary>
    public static class HelicopterModels
    {
        const string ResourcePath = "Models/Helicopter/scene";

        // Размеры в единицах исходного меша (нос вдоль +X, хвост вдоль -X).
        const float SourceNoseX = 0.31f;
        const float SourceTailX = -0.49f;
        const float RealFuselageLength = 15.3f; // UH-60: длина фюзеляжа 15,3 м
        const float RotorDiameter = 16.4f;      // несущий винт 16,4 м
        static readonly Vector2 SourceHub = new Vector2(0.05f, 0f); // ось несущего винта (x, z)
        const float SourceHubY = 0.222f;

        const float TeamTint = 0.3f;
        const float TeamTintBoost = 1.6f;

        static GameObject template;
        static bool loadAttempted;

        public static GameObject Create(Color teamColor)
        {
            if (!EnsureLoaded()) return null;
            GameObject model = Object.Instantiate(template);
            model.name = "HelicopterModel";
            model.SetActive(true);
            TankModels.Tint(model, Color.Lerp(Color.white, teamColor * TeamTintBoost, TeamTint));
            model.AddComponent<HelicopterAnimator>();
            return model;
        }

        static bool EnsureLoaded()
        {
            if (template != null) return true;
            if (loadAttempted) return false;
            loadAttempted = true;

            var source = Resources.Load<GameObject>(ResourcePath);
            if (source == null) return false;
            GameObject instance = Object.Instantiate(source);
            instance.transform.position = Vector3.zero; // поворот корня glTF не трогаем
            MeshFilter filter = instance.GetComponentInChildren<MeshFilter>();
            MeshRenderer renderer = filter != null ? filter.GetComponent<MeshRenderer>() : null;
            if (filter == null || renderer == null || !filter.sharedMesh.isReadable)
            {
                Object.Destroy(instance);
                return false;
            }

            float scale = RealFuselageLength / (SourceNoseX - SourceTailX);
            float centerX = (SourceNoseX + SourceTailX) * 0.5f;
            // Нос из +X в +Z, центр фюзеляжа в нуле, низ на -высоте до центра.
            Quaternion turn = Quaternion.Euler(0f, -90f, 0f);
            Vector3 sourceCenter = new Vector3(centerX, 0.16f, 0f);
            Vector3 Bake(Vector3 p) => turn * ((p - sourceCenter) * scale);

            Mesh baked = BakeMesh(filter, turn, Bake);
            // Ради FPS: 90 тыс. треугольников модели упрощаются в несколько раз.
            Mesh mesh = MeshSimplifier.Simplify(baked, 0.15f, true, 0.1f);
            Debug.Log($"[Line of Fire] Вертолёт: {MeshSimplifier.LastStats}");
            Object.Destroy(baked);

            template = new GameObject("HelicopterTemplate");
            template.SetActive(false);
            if (Application.isPlaying) Object.DontDestroyOnLoad(template);

            var fuselage = new GameObject("Fuselage");
            fuselage.transform.SetParent(template.transform, false);
            fuselage.AddComponent<MeshFilter>().sharedMesh = mesh;
            fuselage.AddComponent<MeshRenderer>().sharedMaterials = renderer.sharedMaterials;

            Vector3 hub = Bake(new Vector3(SourceHub.x, SourceHubY, SourceHub.y));
            BuildRotor(template.transform, "MainRotor", hub, Quaternion.identity, RotorDiameter, 4, 0.53f);

            Object.Destroy(instance);
            return true;
        }

        /// <summary>Меш в новых координатах, без лопастей несущего винта.</summary>
        static Mesh BakeMesh(MeshFilter filter, Quaternion turn, System.Func<Vector3, Vector3> bake)
        {
            Mesh src = filter.sharedMesh;
            Matrix4x4 toWorld = filter.transform.localToWorldMatrix;
            Vector3[] v = src.vertices;
            Vector3[] n = src.normals;
            Vector4[] t = src.tangents;
            var world = new Vector3[v.Length];
            var verts = new Vector3[v.Length];
            var norms = new Vector3[n.Length];
            var tans = new Vector4[t.Length];
            for (int i = 0; i < v.Length; i++)
            {
                world[i] = toWorld.MultiplyPoint3x4(v[i]);
                verts[i] = bake(world[i]);
            }
            for (int i = 0; i < n.Length; i++) norms[i] = (turn * toWorld.MultiplyVector(n[i])).normalized;
            for (int i = 0; i < t.Length; i++)
            {
                Vector3 d = (turn * toWorld.MultiplyVector(t[i])).normalized;
                tans[i] = new Vector4(d.x, d.y, d.z, t[i].w);
            }

            var mesh = new Mesh { name = "Helicopter", indexFormat = src.indexFormat };
            mesh.vertices = verts;
            if (norms.Length == verts.Length) mesh.normals = norms;
            if (tans.Length == verts.Length) mesh.tangents = tans;
            mesh.uv = src.uv;
            mesh.subMeshCount = src.subMeshCount;
            for (int s = 0; s < src.subMeshCount; s++)
            {
                int[] tri = src.GetTriangles(s);
                var kept = new List<int>(tri.Length);
                for (int i = 0; i < tri.Length; i += 3)
                {
                    Vector3 c = (world[tri[i]] + world[tri[i + 1]] + world[tri[i + 2]]) / 3f;
                    if (IsRotorBlade(c)) continue;
                    kept.Add(tri[i]); kept.Add(tri[i + 1]); kept.Add(tri[i + 2]);
                }
                mesh.SetTriangles(kept, s);
            }
            mesh.RecalculateBounds();
            return mesh;
        }

        /// <summary>Точка исходного меша на лопасти несущего винта (четыре лопасти крестом).</summary>
        static bool IsRotorBlade(Vector3 p)
        {
            if (p.y < 0.17f) return false;
            float dx = p.x - SourceHub.x, dz = p.z - SourceHub.y;
            float r = Mathf.Sqrt(dx * dx + dz * dz);
            if (r < 0.1f) return false;
            float angle = Mathf.Atan2(dz, dx) * Mathf.Rad2Deg;
            if (angle < 0f) angle += 360f;
            foreach (float blade in new[] { 0f, 85f, 275f, 360f })
                if (Mathf.Abs(angle - blade) < 14f) return true;
            // Лопасть над хвостовой балкой: узкая и выше балки, до киля.
            return p.x < SourceHub.x && p.x > -0.36f && Mathf.Abs(p.z) < 0.03f && p.y > 0.195f;
        }

        static void BuildRotor(Transform parent, string name, Vector3 position, Quaternion rotation,
                               float diameter, int blades, float chord)
        {
            var rotor = new GameObject(name).transform;
            rotor.SetParent(parent, false);
            rotor.localPosition = position;
            rotor.localRotation = rotation;
            Material dark = Materials.Get(new Color(0.12f, 0.12f, 0.12f));
            float radius = diameter * 0.5f;
            for (int i = 0; i < blades; i++)
            {
                var blade = GameObject.CreatePrimitive(PrimitiveType.Cube);
                blade.name = "Blade";
                Object.Destroy(blade.GetComponent<Collider>());
                blade.transform.SetParent(rotor, false);
                Quaternion around = Quaternion.Euler(0f, i * 360f / blades, 0f);
                blade.transform.localRotation = around;
                blade.transform.localPosition = around * Vector3.forward * radius * 0.5f;
                blade.transform.localScale = new Vector3(chord, 0.06f, radius);
                blade.GetComponent<Renderer>().sharedMaterial = dark;
            }
            // Размытый диск: так вращение видно и на низкой частоте кадров.
            var disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            disc.name = "Blur";
            Object.Destroy(disc.GetComponent<Collider>());
            disc.transform.SetParent(rotor, false);
            disc.transform.localScale = new Vector3(diameter, 0.005f, diameter);
            disc.GetComponent<Renderer>().sharedMaterial = Materials.GetTransparent(new Color(0.1f, 0.1f, 0.1f, 0.18f));
        }
    }

    /// <summary>
    /// Вертолёт в полёте: винты крутятся, корпус наклоняется носом при разгоне
    /// и креном в повороте, слегка покачивается в висении.
    /// </summary>
    public class HelicopterAnimator : MonoBehaviour
    {
        const float MainRotorSpeed = 1100f; // град/с
        const float TailRotorSpeed = 2600f;

        Transform mainRotor, tailRotor;
        Vector3 lastPosition;
        Vector3 velocity;
        float lastYaw;
        float pitch, roll;
        float phase;

        void Start()
        {
            mainRotor = transform.Find("MainRotor");
            tailRotor = transform.Find("TailRotor");
            lastPosition = transform.position;
            lastYaw = transform.eulerAngles.y;
            phase = Random.value * 10f;
        }

        void LateUpdate()
        {
            float dt = Time.deltaTime;
            if (dt <= 0f) return;
            if (mainRotor != null) mainRotor.Rotate(0f, MainRotorSpeed * dt, 0f, Space.Self);
            if (tailRotor != null) tailRotor.Rotate(0f, TailRotorSpeed * dt, 0f, Space.Self);

            Transform root = transform.parent;
            if (root == null) return;
            Vector3 newVelocity = (root.position - lastPosition) / dt;
            lastPosition = root.position;
            Vector3 accel = (newVelocity - velocity) / dt;
            velocity = Vector3.Lerp(velocity, newVelocity, 1f - Mathf.Exp(-6f * dt));

            float yaw = root.eulerAngles.y;
            float yawRate = Mathf.DeltaAngle(lastYaw, yaw) / dt;
            lastYaw = yaw;

            // Нос вниз по скорости и разгону, крен в сторону поворота.
            float forwardSpeed = Vector3.Dot(velocity, root.forward);
            float forwardAccel = Vector3.Dot(accel, root.forward);
            float targetPitch = Mathf.Clamp(forwardSpeed * 0.35f + forwardAccel * 0.6f, -12f, 15f);
            float targetRoll = Mathf.Clamp(-yawRate * 0.25f, -20f, 20f);
            float k = 1f - Mathf.Exp(-3f * dt);
            pitch = Mathf.Lerp(pitch, targetPitch, k);
            roll = Mathf.Lerp(roll, targetRoll, k);

            phase += dt;
            float bob = Mathf.Sin(phase * 1.3f) * 0.25f;
            transform.localPosition = Vector3.up * bob;
            transform.localRotation = Quaternion.Euler(pitch, 0f, roll);
        }
    }
}
