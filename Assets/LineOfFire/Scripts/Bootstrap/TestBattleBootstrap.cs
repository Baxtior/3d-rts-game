using LineOfFire.CameraControl;
using LineOfFire.Combat;
using LineOfFire.Commands;
using LineOfFire.Containers;
using LineOfFire.Core;
using LineOfFire.Selection;
using LineOfFire.UI;
using LineOfFire.Units;
using LineOfFire.Visibility;
using System.Collections.Generic;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;

namespace LineOfFire.Bootstrap
{
    /// <summary>
    /// Собирает тестовый бой из примитивов прямо при запуске: земля, посёлок, укрытия,
    /// навигационная сетка, войска обеих сторон, камера, туман войны и интерфейс.
    /// Так прототип не зависит от ассетов — потом заменим примитивы на модели.
    ///
    /// Сценарий: «Монолит» (красные) держит оборону за мешками с песком на южной окраине посёлка.
    /// Игрок («Эгида», синие) наступает с юга через поле, лесополосу и низкие стенки.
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
        static readonly Color SandbagColor = new Color(0.66f, 0.6f, 0.42f);
        static readonly Color PlayerColor = new Color(0.25f, 0.45f, 0.85f);
        static readonly Color EnemyColor = new Color(0.8f, 0.25f, 0.2f);
        static readonly Color SelectionColor = new Color(0.3f, 1f, 0.4f);

        Transform environment;
        readonly List<CoverObject> covers = new List<CoverObject>();
        readonly List<GarrisonBuilding> houses = new List<GarrisonBuilding>();

        void Awake()
        {
            SimRandom.Reset(SimRandom.DefaultSeed);
            environment = new GameObject("Environment").transform;

            GameObject ground = BuildGround();
            BuildVillage(new Vector3(0f, 0f, 20f));
            BuildEnemyDefenseLine(-6f);
            BuildTreeLine(new Vector3(-60f, 0f, -40f), new Vector3(70f, 0f, -55f), 26);
            BuildMidfieldCover();
            // Коллайдеры должны встать на свои места до расчёта сетки и точек укрытий.
            Physics.SyncTransforms();
            BakeNavMesh(ground);
            CoverPoints.Generate(covers);

            // Игрок
            SpawnGroup(UnitCatalog.Rifleman, Faction.Aegis, PlayerId, PlayerColor, new Vector3(-20f, 0f, -120f), 7);
            SpawnGroup(UnitCatalog.Medic, Faction.Aegis, PlayerId, PlayerColor, new Vector3(-20f, 0f, -126f), 1);
            SpawnGroup(UnitCatalog.MachineGunner, Faction.Aegis, PlayerId, PlayerColor, new Vector3(20f, 0f, -120f), 4);
            SpawnGroup(UnitCatalog.AntiTank, Faction.Aegis, PlayerId, PlayerColor, new Vector3(40f, 0f, -120f), 2);
            SpawnGroup(UnitCatalog.Apc, Faction.Aegis, PlayerId, PlayerColor, new Vector3(0f, 0f, -140f), 1);

            // Противник: в обороне за мешками
            SpawnGroup(Renamed(UnitCatalog.Rifleman, "Мотострелок"), Faction.Monolith, EnemyId, EnemyColor,
                new Vector3(0f, 0f, -3.8f), 7);
            SpawnGroup(UnitCatalog.Medic, Faction.Monolith, EnemyId, EnemyColor, new Vector3(0f, 0f, 1f), 1);
            SpawnGroup(UnitCatalog.MachineGunner, Faction.Monolith, EnemyId, EnemyColor, new Vector3(-16f, 0f, -4.5f), 1);
            SpawnGroup(UnitCatalog.AntiTank, Faction.Monolith, EnemyId, EnemyColor, new Vector3(16f, 0f, -4.5f), 1);
            SpawnGroup(Renamed(UnitCatalog.Apc, "БМП"), Faction.Monolith, EnemyId, EnemyColor, new Vector3(-42f, 0f, 0f), 1);

            // Пулемётчик и стрелок сидят в доме у дороги и стреляют из окон.
            GarrisonBuilding fortifiedHouse = houses[2];
            foreach (Unit u in SpawnGroup(UnitCatalog.MachineGunner, Faction.Monolith, EnemyId, EnemyColor,
                         fortifiedHouse.EntrancePoint(new Vector3(8f, 0f, -20f)), 1))
                fortifiedHouse.TryEnter(u);
            foreach (Unit u in SpawnGroup(UnitCatalog.Rifleman, Faction.Monolith, EnemyId, EnemyColor,
                         fortifiedHouse.EntrancePoint(new Vector3(8f, 0f, -20f)), 1))
                fortifiedHouse.TryEnter(u);

            Camera cam = SetupCamera(new Vector3(0f, 0f, -110f));

            var systems = new GameObject("BattleSystems");
            systems.AddComponent<VisibilitySystem>().Init(PlayerId);
            systems.AddComponent<SelectionManager>().Init(cam, PlayerId);
            systems.AddComponent<HealthBars>().Init(cam, PlayerId);
            systems.AddComponent<BattleHud>().Init(PlayerId);
            systems.AddComponent<ContainerLabels>().Init(cam, PlayerId);
            new GameObject("FogOfWar").AddComponent<FogOfWarOverlay>().Init(PlayerId, MapHalfSize);

            EnsureLight();
        }

        static UnitDefinition Renamed(UnitDefinition def, string name)
        {
            def.displayName = name;
            return def;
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
                GameObject house = Box($"House_{i + 1}", center + offsets[i], new Vector3(w, h, d), HouseColor, CoverType.Heavy);
                var garrison = house.AddComponent<GarrisonBuilding>();
                garrison.SetName($"Дом {i + 1}");
                houses.Add(garrison);
            }
        }

        void BuildEnemyDefenseLine(float z)
        {
            // Мешки с песком: высота 1.1 м — обзор не закрывают, но дают тяжёлое укрытие.
            for (int i = 0; i < 6; i++)
            {
                float x = -25f + i * 10f;
                Box($"Sandbags_{i + 1}", new Vector3(x, 0f, z), new Vector3(7f, 1.1f, 1.2f), SandbagColor, CoverType.Heavy);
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
                var treeCover = tree.AddComponent<CoverObject>();
                treeCover.SetType(CoverType.Light);
                covers.Add(treeCover);
            }
        }

        void BuildMidfieldCover()
        {
            // Низкие стенки на подходе к посёлку: укрытие для наступающих.
            Box("LowWall_1", new Vector3(-40f, 0f, -25f), new Vector3(10f, 1.2f, 0.6f), RockColor, CoverType.Heavy);
            Box("LowWall_2", new Vector3(35f, 0f, -30f), new Vector3(10f, 1.2f, 0.6f), RockColor, CoverType.Heavy);
            Box("LowWall_3", new Vector3(0f, 0f, -35f), new Vector3(8f, 1.2f, 0.6f), RockColor, CoverType.Heavy);
            Box("Wall_Start", new Vector3(60f, 0f, -90f), new Vector3(20f, 1.2f, 0.6f), RockColor, CoverType.Heavy);

            // Высокие камни по флангам: закрывают обзор.
            Box("Rock_1", new Vector3(-80f, 0f, -10f), new Vector3(12f, 3f, 8f), RockColor, CoverType.Heavy);
            Box("Rock_2", new Vector3(85f, 0f, 5f), new Vector3(10f, 4f, 14f), RockColor, CoverType.Heavy);
        }

        GameObject Box(string name, Vector3 basePosition, Vector3 size, Color color, CoverType cover)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(environment);
            go.transform.position = basePosition + Vector3.up * (size.y / 2f);
            go.transform.localScale = size;
            Paint(go, color);
            var coverObject = go.AddComponent<CoverObject>();
            coverObject.SetType(cover);
            covers.Add(coverObject);
            return go;
        }

        void BakeNavMesh(GameObject ground)
        {
            // Сетка строится по всей геометрии сцены. Юниты и туман создаются ПОСЛЕ этого,
            // чтобы не попасть в сетку как препятствия.
            NavMeshSurface surface = ground.AddComponent<NavMeshSurface>();
            surface.collectObjects = CollectObjects.All;
            surface.BuildNavMesh();
        }

        // ---------- Юниты ----------

        List<Unit> SpawnGroup(UnitDefinition def, Faction faction, int owner, Color color, Vector3 center, int count)
        {
            Vector3 facing = owner == PlayerId ? Vector3.forward : Vector3.back;
            float spacing = def.isVehicle ? 6f : 2.2f;
            var result = new List<Unit>(count);
            foreach (Vector3 p in Formation.Box(center, facing, count, spacing))
                result.Add(CreateUnit(def, faction, owner, color, p, facing));
            return result;
        }

        Unit CreateUnit(UnitDefinition def, Faction faction, int owner, Color color, Vector3 position, Vector3 facing)
        {
            // Корневой объект без масштаба: у NavMeshAgent размеры задаются явно.
            var root = new GameObject($"{def.displayName}_{owner}");
            root.transform.position = position;
            root.transform.rotation = Quaternion.LookRotation(facing);

            // Визуальная заглушка
            GameObject body = GameObject.CreatePrimitive(def.isVehicle ? PrimitiveType.Cube : PrimitiveType.Capsule);
            body.name = "Body";
            DestroyImmediate(body.GetComponent<Collider>());
            body.transform.SetParent(root.transform, false);
            if (def.isVehicle)
            {
                body.transform.localScale = new Vector3(2.6f, 2.2f, 6.5f);
                body.transform.localPosition = new Vector3(0f, 1.1f, 0f);
            }
            else
            {
                body.transform.localScale = new Vector3(0.6f, def.height / 2f, 0.6f);
                body.transform.localPosition = new Vector3(0f, def.height / 2f, 0f);
            }
            Paint(body, color);

            // Пулемётчиков отличаем тёмным "стволом".
            if (!def.isVehicle && def.weapon.burstSize >= 6)
            {
                GameObject gun = GameObject.CreatePrimitive(PrimitiveType.Cube);
                gun.name = "MG";
                DestroyImmediate(gun.GetComponent<Collider>());
                gun.transform.SetParent(root.transform, false);
                gun.transform.localScale = new Vector3(0.15f, 0.15f, 1.1f);
                gun.transform.localPosition = new Vector3(0.3f, 1.2f, 0.4f);
                Paint(gun, new Color(0.1f, 0.1f, 0.1f));
            }

            // Гранатомётчика отличаем трубой на плече.
            if (!def.isVehicle && def.weapon.vsArmor >= 1f)
            {
                GameObject tube = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                tube.name = "RPG";
                DestroyImmediate(tube.GetComponent<Collider>());
                tube.transform.SetParent(root.transform, false);
                tube.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                tube.transform.localScale = new Vector3(0.18f, 0.6f, 0.18f);
                tube.transform.localPosition = new Vector3(0.28f, 1.55f, 0.1f);
                Paint(tube, new Color(0.25f, 0.3f, 0.2f));
            }

            // Медика отличаем белой повязкой.
            if (def.isMedic)
            {
                GameObject band = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                band.name = "MedicBand";
                DestroyImmediate(band.GetComponent<Collider>());
                band.transform.SetParent(body.transform, false);
                band.transform.localScale = new Vector3(1.05f, 0.08f, 1.05f);
                band.transform.localPosition = new Vector3(0f, 0.35f, 0f);
                Paint(band, Color.white);
            }

            // Коллайдер для клика мышью
            var col = root.AddComponent<CapsuleCollider>();
            col.radius = def.isVehicle ? 2f : 0.45f;
            col.height = def.isVehicle ? 2.4f : def.height;
            col.center = new Vector3(0f, col.height / 2f, 0f);

            // Кольцо выделения
            GameObject ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ring.name = "SelectionRing";
            DestroyImmediate(ring.GetComponent<Collider>());
            ring.transform.SetParent(root.transform, false);
            float ringSize = def.isVehicle ? 7f : 1.3f;
            ring.transform.localScale = new Vector3(ringSize, 0.02f, ringSize);
            ring.transform.localPosition = new Vector3(0f, 0.03f, 0f);
            Paint(ring, SelectionColor);

            // RequireComponent у Unit добавит NavMeshAgent сам.
            Unit unit = root.AddComponent<Unit>();
            unit.Configure(def, faction, owner, ring);
            if (NavMesh.SamplePosition(position, out NavMeshHit hit, 5f, NavMesh.AllAreas))
                unit.Agent.Warp(hit.position);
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
            foreach (var l in FindObjectsByType<Light>())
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
