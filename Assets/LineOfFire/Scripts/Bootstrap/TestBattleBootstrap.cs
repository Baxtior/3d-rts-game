using LineOfFire.CameraControl;
using LineOfFire.Commands;
using LineOfFire.Core;
using LineOfFire.Selection;
using LineOfFire.Units;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;

namespace LineOfFire.Bootstrap
{
    /// <summary>
    /// Собирает тестовую карту из примитивов прямо при запуске: земля, посёлок, лесополоса,
    /// навигационная сетка, два отделения и БТР игрока, отделение противника, камера.
    /// Так прототип не зависит от ассетов — потом заменим примитивы на модели.
    /// </summary>
    public class TestBattleBootstrap : MonoBehaviour
    {
        const int PlayerId = 0;
        const int EnemyId = 1;
        const float MapHalfSize = 200f; // карта 400 × 400 м

        static readonly Color GroundColor = new Color(0.36f, 0.42f, 0.27f);
        static readonly Color HouseColor = new Color(0.62f, 0.58f, 0.52f);
        static readonly Color TreeColor = new Color(0.18f, 0.32f, 0.16f);
        static readonly Color RockColor = new Color(0.45f, 0.45f, 0.45f);
        static readonly Color PlayerColor = new Color(0.25f, 0.45f, 0.85f);
        static readonly Color EnemyColor = new Color(0.8f, 0.25f, 0.2f);
        static readonly Color SelectionColor = new Color(0.3f, 1f, 0.4f);

        Transform environment;

        void Awake()
        {
            environment = new GameObject("Environment").transform;

            GameObject ground = BuildGround();
            BuildVillage(new Vector3(0f, 0f, 20f));
            BuildTreeLine(new Vector3(-60f, 0f, -40f), new Vector3(70f, 0f, -55f), 26);
            BuildRocks();
            BakeNavMesh(ground);

            SpawnSquad("Стрелок", Faction.Aegis, PlayerId, PlayerColor, new Vector3(-20f, 0f, -120f), 8);
            SpawnSquad("Пулемётчик", Faction.Aegis, PlayerId, PlayerColor, new Vector3(20f, 0f, -120f), 4);
            SpawnVehicle("БТР", Faction.Aegis, PlayerId, PlayerColor, new Vector3(0f, 0f, -140f));
            SpawnSquad("Мотострелок", Faction.Monolith, EnemyId, EnemyColor, new Vector3(0f, 0f, 120f), 8);

            Camera cam = SetupCamera(new Vector3(0f, 0f, -110f));
            new GameObject("SelectionManager").AddComponent<SelectionManager>().Init(cam, PlayerId);
            EnsureLight();
        }

        // ---------- Карта ----------

        GameObject BuildGround()
        {
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            ground.transform.SetParent(environment);
            // Plane по умолчанию 10 × 10 м.
            ground.transform.localScale = new Vector3(MapHalfSize / 5f, 1f, MapHalfSize / 5f);
            Paint(ground, GroundColor);
            return ground;
        }

        void BuildVillage(Vector3 center)
        {
            // 7 домов вдоль "улицы" — позже их можно будет занимать гарнизоном.
            Vector3[] offsets =
            {
                new Vector3(-30f, 0f, -12f), new Vector3(-12f, 0f, -14f), new Vector3(8f, 0f, -12f),
                new Vector3(28f, 0f, -14f), new Vector3(-22f, 0f, 14f), new Vector3(0f, 0f, 16f),
                new Vector3(22f, 0f, 14f)
            };
            for (int i = 0; i < offsets.Length; i++)
            {
                float w = 8f + (i % 3) * 2f, d = 10f, h = 5f + (i % 2) * 3f;
                Box($"House_{i + 1}", center + offsets[i], new Vector3(w, h, d), HouseColor);
            }
        }

        void BuildTreeLine(Vector3 from, Vector3 to, int count)
        {
            var rnd = new System.Random(42); // фиксированное зерно — карта всегда одинаковая
            for (int i = 0; i < count; i++)
            {
                Vector3 p = Vector3.Lerp(from, to, i / (float)(count - 1));
                p += new Vector3((float)rnd.NextDouble() * 4f - 2f, 0f, (float)rnd.NextDouble() * 6f - 3f);
                GameObject tree = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                tree.name = $"Tree_{i + 1}";
                tree.transform.SetParent(environment);
                tree.transform.position = p + Vector3.up * 4f;
                tree.transform.localScale = new Vector3(1.6f, 4f, 1.6f);
                Paint(tree, TreeColor);
            }
        }

        void BuildRocks()
        {
            Box("Rock_1", new Vector3(-80f, 0f, 60f), new Vector3(12f, 3f, 8f), RockColor);
            Box("Rock_2", new Vector3(90f, 0f, 40f), new Vector3(10f, 4f, 14f), RockColor);
            Box("Wall_1", new Vector3(60f, 0f, -90f), new Vector3(20f, 1.2f, 0.6f), RockColor);
        }

        GameObject Box(string name, Vector3 basePosition, Vector3 size, Color color)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(environment);
            go.transform.position = basePosition + Vector3.up * (size.y / 2f);
            go.transform.localScale = size;
            Paint(go, color);
            return go;
        }

        void BakeNavMesh(GameObject ground)
        {
            // Сетка строится по всей геометрии сцены. Юниты создаются ПОСЛЕ этого,
            // чтобы они сами не попали в сетку как препятствия.
            NavMeshSurface surface = ground.AddComponent<NavMeshSurface>();
            surface.collectObjects = CollectObjects.All;
            surface.BuildNavMesh();
        }

        // ---------- Юниты ----------

        void SpawnSquad(string unitName, Faction faction, int owner, Color color, Vector3 center, int count)
        {
            var facing = owner == PlayerId ? Vector3.forward : Vector3.back;
            var slots = Formation.Box(center, facing, count, 2.2f);
            foreach (Vector3 p in slots)
                CreateUnit(unitName, faction, owner, color, p, isVehicle: false);
        }

        void SpawnVehicle(string unitName, Faction faction, int owner, Color color, Vector3 position)
        {
            CreateUnit(unitName, faction, owner, color, position, isVehicle: true);
        }

        Unit CreateUnit(string unitName, Faction faction, int owner, Color color, Vector3 position, bool isVehicle)
        {
            // Корневой объект без масштаба: у NavMeshAgent размеры задаются явно.
            var root = new GameObject($"{unitName}_{owner}");
            root.transform.position = position;
            root.transform.rotation = Quaternion.LookRotation(owner == PlayerId ? Vector3.forward : Vector3.back);

            // Визуальная заглушка
            GameObject body = GameObject.CreatePrimitive(isVehicle ? PrimitiveType.Cube : PrimitiveType.Capsule);
            body.name = "Body";
            Destroy(body.GetComponent<Collider>());
            body.transform.SetParent(root.transform, false);
            if (isVehicle)
            {
                body.transform.localScale = new Vector3(2.6f, 2.2f, 6.5f);
                body.transform.localPosition = new Vector3(0f, 1.1f, 0f);
            }
            else
            {
                body.transform.localScale = new Vector3(0.6f, 0.9f, 0.6f); // рост 1.8 м
                body.transform.localPosition = new Vector3(0f, 0.9f, 0f);
            }
            Paint(body, color);

            // Коллайдер для клика мышью
            var col = root.AddComponent<CapsuleCollider>();
            col.radius = isVehicle ? 2f : 0.45f;
            col.height = isVehicle ? 2.4f : 1.8f;
            col.center = new Vector3(0f, col.height / 2f, 0f);

            // Кольцо выделения
            GameObject ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ring.name = "SelectionRing";
            Destroy(ring.GetComponent<Collider>());
            ring.transform.SetParent(root.transform, false);
            float ringSize = isVehicle ? 7f : 1.3f;
            ring.transform.localScale = new Vector3(ringSize, 0.02f, ringSize);
            ring.transform.localPosition = new Vector3(0f, 0.03f, 0f);
            Paint(ring, SelectionColor);

            // Навигация (RequireComponent у Unit добавит NavMeshAgent сам)
            Unit unit = root.AddComponent<Unit>();
            NavMeshAgent agent = unit.Agent;
            agent.radius = isVehicle ? 1.8f : 0.4f;
            agent.height = isVehicle ? 2.4f : 1.8f;
            agent.speed = isVehicle ? 9f : 4.5f;
            agent.acceleration = isVehicle ? 6f : 20f;
            agent.angularSpeed = isVehicle ? 120f : 720f;
            agent.stoppingDistance = 0.2f;
            agent.autoBraking = true;
            agent.avoidancePriority = isVehicle ? 30 : 50;
            if (NavMesh.SamplePosition(position, out NavMeshHit hit, 5f, NavMesh.AllAreas))
                agent.Warp(hit.position);

            unit.Configure(unitName, faction, owner, ring);
            return unit;
        }

        // ---------- Камера и свет ----------

        Camera SetupCamera(Vector3 focus)
        {
            Camera cam = Camera.main;
            if (cam == null)
            {
                var camGo = new GameObject("Main Camera") { tag = "MainCamera" };
                cam = camGo.AddComponent<Camera>();
                camGo.AddComponent<AudioListener>();
            }
            cam.farClipPlane = 1500f;

            var rig = new GameObject("CameraRig");
            rig.transform.position = focus;
            cam.transform.SetParent(rig.transform, false);
            var controller = rig.AddComponent<RtsCameraController>();
            controller.Init(cam, new Vector2(-MapHalfSize, -MapHalfSize), new Vector2(MapHalfSize, MapHalfSize));
            return cam;
        }

        static void EnsureLight()
        {
            foreach (var l in FindObjectsByType<Light>(FindObjectsSortMode.None))
                if (l.type == LightType.Directional) return;

            var go = new GameObject("Sun");
            var light = go.AddComponent<Light>();
            light.type = LightType.Directional;
            light.intensity = 1.1f;
            light.shadows = LightShadows.Soft;
            go.transform.rotation = Quaternion.Euler(50f, -30f, 0f);
        }

        static void Paint(GameObject go, Color color)
        {
            go.GetComponent<Renderer>().sharedMaterial = Materials.Get(color);
        }
    }
}
