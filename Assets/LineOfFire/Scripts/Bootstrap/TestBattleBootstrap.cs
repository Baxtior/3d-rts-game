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
    /// Собирает бой из примитивов прямо при запуске: карту (MapBuilder), войска обеих сторон,
    /// камеру, туман войны и интерфейс. Так прототип не зависит от ассетов — потом заменим примитивы на модели.
    ///
    /// Карта «Ольховая переправа» симметрична: «Эгида» (синие) начинает на юге, «Монолит» (красные) — на севере,
    /// у обоих одинаковые штаб, казарма, грузовик и стартовый отряд. Между ними река с мостами и бродами.
    /// Победа — уничтожить штаб противника или удерживать 3 из 5 точек 5 минут.
    /// </summary>
    public class TestBattleBootstrap : MonoBehaviour
    {
        const int PlayerId = 0;
        const int EnemyId = 1;
        const float MapHalfSize = MapBuilder.HalfSize; // карта 600 × 600 м

        [Tooltip("Сложность ИИ противника. Выбирается в меню перед боем.")]
        [SerializeField] AiDifficulty aiDifficulty = AiDifficulty.Normal;

        /// <summary>
        /// Фракция игрока на юге (одиночная игра и хост). Противник получает другую.
        /// Клиент сетевой игры узнаёт фракции по штабам, которые пришлёт хост.
        /// </summary>
        public static Faction HostFaction = Faction.Aegis;

        Transform environment;
        MapBuilder map;

        void Awake()
        {
            SimRandom.Reset(SimRandom.DefaultSeed);
            environment = new GameObject("Environment").transform;

            map = new MapBuilder(environment);
            map.Build();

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

            PlayerEconomy.Register(PlayerId, HostFaction);
            PlayerEconomy.Register(EnemyId, FactionRoster.Opponent(HostFaction));

            var systems = new GameObject("BattleSystems");
            // Хост начинает рассылать появление юнитов ещё до того, как их создаст.
            if (mode == NetMode.Host) systems.AddComponent<NetHostSync>().Init(connection);
            if (mode == NetMode.Client) systems.AddComponent<NetClientSync>().Init(connection);

            if (mode != NetMode.Client) SpawnArmies(mode);

            // Камера у своей базы. Игрок 1 смотрит с севера на юг.
            Vector3 focus = MapBuilder.SouthArmy + new Vector3(0f, 0f, -15f);
            Camera cam = localPlayer == PlayerId
                ? SetupCamera(focus, 0f)
                : SetupCamera(MapBuilder.Mirror(focus), 180f);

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
            systems.AddComponent<MinimapPanel>().Init(map.Minimap, MapHalfSize,
                cam.transform.parent.GetComponent<RtsCameraController>(), selection, localPlayer);
            systems.AddComponent<AlertSystem>().Init(localPlayer, cam.transform.parent.GetComponent<RtsCameraController>());
            if (mode != NetMode.Offline) systems.AddComponent<NetStatusOverlay>();
            new GameObject("FogOfWar").AddComponent<FogOfWarOverlay>().Init(localPlayer, MapHalfSize);
            // Ничьи самолёты над картой, для атмосферы.
            new GameObject("AmbientAircraft").AddComponent<AmbientAircraft>().Init(MapHalfSize);
        }

        bool battleStarted;

        void Update()
        {
            // Тест нагрузки для плейтеста: по 10 стрелков каждой стороне у их баз.
            if (!battleStarted || NetSession.Mode != NetMode.Offline || !GameInput.StressTestPressed) return;
            Faction enemy = FactionRoster.Opponent(HostFaction);
            SpawnGroup(UnitCatalog.Get("rifleman", HostFaction), HostFaction, PlayerId, MapBuilder.SouthArmy, 10);
            SpawnGroup(UnitCatalog.Get("rifleman", enemy), enemy, EnemyId, MapBuilder.Mirror(MapBuilder.SouthArmy), 10);
        }

        void SpawnArmies(NetMode mode)
        {
            SpawnSide(PlayerId, HostFaction, false);
            SpawnSide(EnemyId, FactionRoster.Opponent(HostFaction), true);
        }

        void SpawnSide(int owner, Faction faction, bool north)
        {
            Vector3 P(Vector3 south) => north ? MapBuilder.Mirror(south) : south;
            Vector3 forward = north ? Vector3.back : Vector3.forward;

            UnitFactory.Create("hq", faction, owner, P(MapBuilder.SouthHq), forward);
            // Казарма — на своём месте внутри базы штаба.
            if (LineOfFire.Base.BaseSlots.TryGet(P(MapBuilder.SouthHq), "barracks", out var barracksSlot))
                UnitFactory.Create("barracks", faction, owner, barracksSlot.position,
                                   Quaternion.Euler(0f, barracksSlot.yaw, 0f) * Vector3.forward);
            UnitFactory.Create("truck", faction, owner, P(MapBuilder.SouthTruck), north ? Vector3.left : Vector3.right);

            // Старт у фракций разный (правило №1: асимметрия).
            Vector3 army = MapBuilder.SouthArmy;
            if (faction == Faction.Aegis)
            {
                // Мало, но элита: операторы, ПТРК, глаза в небе.
                SpawnGroup(UnitCatalog.Get("rifleman", faction), faction, owner, P(army + new Vector3(-14f, 0f, 0f)), 5);
                SpawnGroup(UnitCatalog.Get("medic", faction), faction, owner, P(army + new Vector3(-14f, 0f, -6f)), 1);
                SpawnGroup(UnitCatalog.Get("mg", faction), faction, owner, P(army + new Vector3(4f, 0f, 0f)), 1);
                SpawnGroup(UnitCatalog.Get("at", faction), faction, owner, P(army + new Vector3(12f, 0f, 0f)), 1);
                SpawnGroup(UnitCatalog.Get("engineer", faction), faction, owner, P(army + new Vector3(12f, 0f, -6f)), 1);
                SpawnGroup(UnitCatalog.Get("recon_drone", faction), faction, owner, P(army + new Vector3(0f, 0f, -10f)), 1);
                // Вертолёт пока выдаётся только на старте, нанять его нельзя.
                SpawnGroup(UnitCatalog.Get("heli", faction), faction, owner, P(army + new Vector3(-30f, 0f, -20f)), 1);
            }
            else
            {
                // Масса и броня: много мотострелков, гранатомёты, сапёры и танк.
                SpawnGroup(UnitCatalog.Get("rifleman", faction), faction, owner, P(army + new Vector3(-14f, 0f, 0f)), 9);
                SpawnGroup(UnitCatalog.Get("medic", faction), faction, owner, P(army + new Vector3(-14f, 0f, -8f)), 1);
                SpawnGroup(UnitCatalog.Get("mg", faction), faction, owner, P(army + new Vector3(4f, 0f, 0f)), 2);
                SpawnGroup(UnitCatalog.Get("at", faction), faction, owner, P(army + new Vector3(12f, 0f, 0f)), 2);
                SpawnGroup(UnitCatalog.Get("engineer", faction), faction, owner, P(army + new Vector3(12f, 0f, -6f)), 2);
                SpawnGroup(UnitCatalog.Get("tank", faction), faction, owner, P(army + new Vector3(0f, 0f, -14f)), 1);
            }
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
    }
}
