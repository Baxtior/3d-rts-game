using LineOfFire.AI;
using LineOfFire.Base;
using LineOfFire.CameraControl;
using LineOfFire.Combat;
using LineOfFire.Commands;
using LineOfFire.Containers;
using LineOfFire.Core;
using LineOfFire.Economy;
using LineOfFire.Network;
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
    /// Сценарий: «Монолит» (красные) держит оборону за мешками с песком на южной окраине посёлка,
    /// его штаб — на севере карты. Игрок («Эгида», синие) начинает со штабом на юге,
    /// захватывает точки снабжения, строит казарму и завод и наступает через поле и лесополосу.
    /// Победа — уничтожить штаб противника или удерживать 2 из 3 точек 5 минут.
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
        static readonly Color DepotColor = new Color(0.35f, 0.38f, 0.3f);
        static readonly Color FuelTankColor = new Color(0.75f, 0.6f, 0.2f);

        [Tooltip("Сложность ИИ противника. Выбирается в меню перед боем.")]
        [SerializeField] AiDifficulty aiDifficulty = AiDifficulty.Normal;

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
            // Холм к западу от посёлка: с вершины видно дальше, за ним можно спрятать войска.
            BuildHill("Hill", new Vector3(-80f, 0f, 55f), 28f, 8f, 7f);
            BuildSupplyDepot("Склад_Юг", new Vector3(100f, 0f, -160f));
            BuildSupplyDepot("Склад_Север", new Vector3(-100f, 0f, 160f));
            // Коллайдеры должны встать на свои места до расчёта сетки и точек укрытий.
            Physics.SyncTransforms();
            BakeNavMesh(ground);
            CoverPoints.Generate(covers);

            BuildCapturePoint("Альфа", new Vector3(-70f, 0f, -80f));
            BuildCapturePoint("Браво", new Vector3(0f, 0f, 58f));
            BuildCapturePoint("Чарли", new Vector3(80f, 0f, -40f));

            EnsureLight();

            // Карта одинакова на обоих компьютерах. Что дальше — одиночный бой, хост или клиент — выбирают в меню.
            gameObject.AddComponent<LobbyMenu>().Init(this);
        }

        public AiDifficulty AiLevel
        {
            get => aiDifficulty;
            set => aiDifficulty = value;
        }

        /// <summary>
        /// Начать бой. В одиночной игре и на хосте здесь создаются войска обеих сторон,
        /// на клиенте — только интерфейс: юниты пришлёт хост.
        /// </summary>
        public void StartBattle(NetMode mode, NetConnection connection)
        {
            NetSession.Begin(mode, connection);
            battleStarted = true;
            int localPlayer = NetSession.LocalPlayerId;

            PlayerEconomy.Register(PlayerId, Faction.Aegis);
            PlayerEconomy.Register(EnemyId, Faction.Monolith);

            var systems = new GameObject("BattleSystems");
            // Хост начинает рассылать появление юнитов ещё до того, как их создаст.
            if (mode == NetMode.Host) systems.AddComponent<NetHostSync>().Init(connection);
            if (mode == NetMode.Client) systems.AddComponent<NetClientSync>().Init(connection);

            if (mode != NetMode.Client) SpawnArmies(mode);

            // Камера у своей базы. Игрок 1 смотрит с севера на юг.
            Camera cam = localPlayer == PlayerId
                ? SetupCamera(new Vector3(-15f, 0f, -150f), 0f)
                : SetupCamera(new Vector3(10f, 0f, 140f), 180f);

            systems.AddComponent<VisibilitySystem>().Init(localPlayer);
            var selection = systems.AddComponent<SelectionManager>();
            selection.Init(cam, localPlayer);
            systems.AddComponent<BuildPlacement>().Init(cam, localPlayer);
            systems.AddComponent<EconomySystem>();
            systems.AddComponent<global::LineOfFire.Abilities.AbilitySystem>();
            systems.AddComponent<BattleRules>().Init(PlayerId, EnemyId);
            EnemyCommander commander = null;
            if (mode == NetMode.Offline)
            {
                commander = systems.AddComponent<EnemyCommander>();
                commander.Init(EnemyId, PlayerId, aiDifficulty);
            }
            systems.AddComponent<HealthBars>().Init(cam, localPlayer);
            systems.AddComponent<BattleHud>().Init(localPlayer, commander);
            systems.AddComponent<BasePanel>().Init(selection, cam, localPlayer);
            systems.AddComponent<GeneralPanel>().Init(cam, localPlayer);
            systems.AddComponent<ContainerLabels>().Init(cam, localPlayer);
            if (mode != NetMode.Offline) systems.AddComponent<NetStatusOverlay>();
            new GameObject("FogOfWar").AddComponent<FogOfWarOverlay>().Init(localPlayer, MapHalfSize);
        }

        bool battleStarted;

        void Update()
        {
            // Тест нагрузки для плейтеста: по 10 стрелков каждой стороне у их баз.
            if (!battleStarted || NetSession.Mode != NetMode.Offline || !GameInput.StressTestPressed) return;
            SpawnGroup(UnitCatalog.Rifleman, Faction.Aegis, PlayerId, new Vector3(-30f, 0f, -140f), 10);
            SpawnGroup(Renamed(UnitCatalog.Rifleman, "Мотострелок"), Faction.Monolith, EnemyId, new Vector3(0f, 0f, 130f), 10);
        }

        void SpawnArmies(NetMode mode)
        {
            // Игрок: штаб, грузовик и ударная группа.
            UnitFactory.Create("hq", Faction.Aegis, PlayerId, new Vector3(-30f, 0f, -175f), Vector3.forward);
            UnitFactory.Create("truck", Faction.Aegis, PlayerId, new Vector3(-12f, 0f, -168f), Vector3.right);
            // По сети у второго игрока на старте есть казарма — даём её и первому.
            if (mode == NetMode.Host)
                UnitFactory.Create("barracks", Faction.Aegis, PlayerId, new Vector3(-62f, 0f, -168f), Vector3.forward);
            SpawnGroup(UnitCatalog.Rifleman, Faction.Aegis, PlayerId, new Vector3(-20f, 0f, -120f), 7);
            SpawnGroup(UnitCatalog.Medic, Faction.Aegis, PlayerId, new Vector3(-20f, 0f, -126f), 1);
            SpawnGroup(UnitCatalog.MachineGunner, Faction.Aegis, PlayerId, new Vector3(20f, 0f, -120f), 2);
            SpawnGroup(UnitCatalog.AntiTank, Faction.Aegis, PlayerId, new Vector3(40f, 0f, -120f), 1);
            SpawnGroup(UnitCatalog.Apc, Faction.Aegis, PlayerId, new Vector3(0f, 0f, -140f), 1);

            // Противник: штаб и казарма на севере, оборона за мешками у посёлка.
            UnitFactory.Create("hq", Faction.Monolith, EnemyId, new Vector3(0f, 0f, 170f), Vector3.back);
            UnitFactory.Create("barracks", Faction.Monolith, EnemyId, new Vector3(30f, 0f, 160f), Vector3.back);
            SpawnGroup(Renamed(UnitCatalog.Rifleman, "Мотострелок"), Faction.Monolith, EnemyId,
                new Vector3(0f, 0f, -3.8f), 7);
            SpawnGroup(UnitCatalog.Medic, Faction.Monolith, EnemyId, new Vector3(0f, 0f, 1f), 1);
            SpawnGroup(UnitCatalog.MachineGunner, Faction.Monolith, EnemyId, new Vector3(-16f, 0f, -4.5f), 1);
            SpawnGroup(UnitCatalog.AntiTank, Faction.Monolith, EnemyId, new Vector3(16f, 0f, -4.5f), 1);
            SpawnGroup(Renamed(UnitCatalog.Apc, "БМП"), Faction.Monolith, EnemyId, new Vector3(-42f, 0f, 0f), 1);
            // Отделение охраняет точку «Браво» за посёлком.
            SpawnGroup(Renamed(UnitCatalog.Rifleman, "Мотострелок"), Faction.Monolith, EnemyId,
                new Vector3(0f, 0f, 62f), 3);

            // Пулемётчик и стрелок сидят в доме у дороги и стреляют из окон.
            GarrisonBuilding fortifiedHouse = houses[2];
            foreach (Unit u in SpawnGroup(UnitCatalog.MachineGunner, Faction.Monolith, EnemyId,
                         fortifiedHouse.EntrancePoint(new Vector3(8f, 0f, -20f)), 1))
                fortifiedHouse.TryEnter(u);
            foreach (Unit u in SpawnGroup(UnitCatalog.Rifleman, Faction.Monolith, EnemyId,
                         fortifiedHouse.EntrancePoint(new Vector3(8f, 0f, -20f)), 1))
                fortifiedHouse.TryEnter(u);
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

        List<Unit> SpawnGroup(UnitDefinition def, Faction faction, int owner, Vector3 center, int count)
        {
            Vector3 facing = owner == PlayerId ? Vector3.forward : Vector3.back;
            float spacing = def.isVehicle ? 6f : 2.2f;
            var result = new List<Unit>(count);
            foreach (Vector3 p in Formation.Box(center, facing, count, spacing))
                result.Add(UnitFactory.Create(def, faction, owner, p, facing));
            return result;
        }

        static readonly Color HillColor = new Color(0.4f, 0.45f, 0.28f);

        /// <summary>
        /// Холм — усечённый конус из своей сетки. Склон пологий (около 20°), поэтому навигационная сетка
        /// проходит по нему, а коллайдер закрывает обзор тем, кто за холмом.
        /// </summary>
        void BuildHill(string name, Vector3 center, float baseRadius, float topRadius, float height)
        {
            const int segments = 32;
            var vertices = new List<Vector3>();
            var triangles = new List<int>();

            // Кольца: основание, вершина, центр вершины.
            for (int i = 0; i < segments; i++)
            {
                float a = i * Mathf.PI * 2f / segments;
                var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                vertices.Add(dir * baseRadius);
                vertices.Add(dir * topRadius + Vector3.up * height);
            }
            int top = vertices.Count;
            vertices.Add(Vector3.up * height);

            for (int i = 0; i < segments; i++)
            {
                int b0 = i * 2, t0 = i * 2 + 1;
                int b1 = (i + 1) % segments * 2, t1 = b1 + 1;
                // Склон (обход по часовой стрелке, если смотреть снаружи).
                triangles.AddRange(new[] { b0, t0, b1 });
                triangles.AddRange(new[] { b1, t0, t1 });
                // Плоская вершина.
                triangles.AddRange(new[] { top, t1, t0 });
            }

            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            var go = new GameObject(name);
            go.transform.SetParent(environment);
            go.transform.position = center;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = Materials.Get(HillColor);
            go.AddComponent<MeshCollider>().sharedMesh = mesh;
        }

        // ---------- Экономика на карте ----------

        /// <summary>Склад топлива: бетонная площадка с цистернами. Грузовики возят отсюда топливо в штаб.</summary>
        void BuildSupplyDepot(string name, Vector3 position)
        {
            GameObject pad = Box(name, position, new Vector3(8f, 2.5f, 8f), DepotColor, CoverType.Heavy);
            pad.AddComponent<SupplyDepot>();
            for (int i = 0; i < 2; i++)
            {
                GameObject tank = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                tank.name = "FuelTank";
                DestroyImmediate(tank.GetComponent<Collider>());
                tank.transform.SetParent(pad.transform, false);
                // Дочерний объект живёт в масштабе площадки (8 × 2.5 × 8).
                tank.transform.localPosition = new Vector3(i == 0 ? -0.22f : 0.22f, 0.9f, 0f);
                tank.transform.localScale = new Vector3(0.3f, 0.5f, 0.3f);
                Paint(tank, FuelTankColor);
            }
        }

        /// <summary>Точка снабжения: круг захвата и флагшток. Коллайдеров нет — они не мешают ни ходьбе, ни обзору.</summary>
        void BuildCapturePoint(string name, Vector3 position)
        {
            var root = new GameObject($"CapturePoint_{name}");
            root.transform.SetParent(environment);
            root.transform.position = position;

            GameObject disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            disc.name = "Area";
            DestroyImmediate(disc.GetComponent<Collider>());
            disc.transform.SetParent(root.transform, false);
            disc.transform.localScale = new Vector3(CapturePoint.Radius * 2f, 0.02f, CapturePoint.Radius * 2f);
            disc.transform.localPosition = new Vector3(0f, 0.04f, 0f);

            GameObject pole = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pole.name = "Pole";
            DestroyImmediate(pole.GetComponent<Collider>());
            pole.transform.SetParent(root.transform, false);
            pole.transform.localScale = new Vector3(0.15f, 3f, 0.15f);
            pole.transform.localPosition = new Vector3(0f, 3f, 0f);
            Paint(pole, new Color(0.2f, 0.2f, 0.2f));

            GameObject flag = GameObject.CreatePrimitive(PrimitiveType.Cube);
            flag.name = "Flag";
            DestroyImmediate(flag.GetComponent<Collider>());
            flag.transform.SetParent(root.transform, false);
            flag.transform.localScale = new Vector3(0.05f, 1.1f, 1.8f);
            flag.transform.localPosition = new Vector3(0f, 5.3f, 0.95f);

            root.AddComponent<CapturePoint>().Init(name, flag.GetComponent<Renderer>(), disc.GetComponent<Renderer>());
        }

        // ---------- Камера и свет ----------

        Camera SetupCamera(Vector3 focus, float yaw)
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
            rig.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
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
