using System;
using LineOfFire.Units;
using UnityEngine;

namespace LineOfFire.Abilities
{
    public enum AbilityType : byte
    {
        Recon = 0,
        Smoke = 1,
        Artillery = 2,
        Precision = 3,  // «Эгида»: высокоточный удар по одной цели
        Barrage = 4     // «Монолит»: огневой вал по большой площади
    }

    /// <summary>Описание способности генерала.</summary>
    public class AbilityDefinition
    {
        public AbilityType type;
        public string displayName;
        public string description;
        [Tooltip("Цена в очках командования")] public int cost;
        [Tooltip("Перезарядка, с")] public float cooldown;
        [Tooltip("Радиус действия, м")] public float radius;
        [Tooltip("Сколько длится эффект, с")] public float duration;
    }

    public static class AbilityCatalog
    {
        public static readonly AbilityDefinition[] All =
        {
            new AbilityDefinition
            {
                type = AbilityType.Recon, displayName = "Разведка с воздуха",
                description = "Открывает круг 40 м на 15 с: видно всех, даже за домами.",
                cost = 1, cooldown = 45f, radius = 50f, duration = 20f
            },
            new AbilityDefinition
            {
                type = AbilityType.Smoke, displayName = "Дымовая завеса",
                description = "Дым 10 м на 25 с: сквозь него никто не видит и не стреляет.",
                cost = 1, cooldown = 40f, radius = 10f, duration = 25f
            },
            new AbilityDefinition
            {
                type = AbilityType.Artillery, displayName = "Артудар",
                description = "Через 3 с — 8 снарядов по кругу 14 м. Бьёт и по своим!",
                cost = 3, cooldown = 120f, radius = 14f, duration = 3f
            },
            new AbilityDefinition
            {
                type = AbilityType.Precision, displayName = "Высокоточный удар",
                description = "Через 2 с — две управляемые ракеты точно в точку. Убивает танк.",
                cost = 2, cooldown = 75f, radius = 4f, duration = 2f
            },
            new AbilityDefinition
            {
                type = AbilityType.Barrage, displayName = "Огневой вал",
                description = "Через 5 с — 22 снаряда по кругу 28 м. Стирает оборону, бьёт и по своим!",
                cost = 5, cooldown = 210f, radius = 28f, duration = 5f
            }
        };

        public const int TypeCount = 5;

        public static AbilityDefinition Get(AbilityType type) => All[(int)type];

        static readonly AbilityDefinition[] aegis = { All[0], All[1], All[3] };
        static readonly AbilityDefinition[] monolith = { All[1], All[2], All[4] };

        /// <summary>Три способности генерала этой фракции (F1–F3).</summary>
        public static AbilityDefinition[] ForFaction(Faction f) => f == Faction.Aegis ? aegis : monolith;

        public static bool Has(Faction f, AbilityType type)
        {
            foreach (AbilityDefinition d in ForFaction(f))
                if (d.type == type) return true;
            return false;
        }
    }

    /// <summary>
    /// Способности генерала и очки командования — новый ресурс.
    /// Очки капают со временем (1 в минуту) и даются за уничтожение врагов (дороже враг — больше очков).
    /// Тратятся на способности, у каждой своя перезарядка.
    /// Решает хост (или одиночная игра); клиенту очки и перезарядки приходят в снимке боя.
    /// </summary>
    public static class GeneralAbilities
    {
        public const int Players = 2;
        public const float StartPoints = 1f;
        public const float MaxPoints = 10f;
        public const float PointsPerSecond = 1f / 60f;

        static readonly float[] points = new float[Players];
        static readonly float[,] cooldowns = new float[Players, AbilityCatalog.TypeCount];

        /// <summary>Способность сработала (игрок, тип, точка) — хост пересылает это клиенту.</summary>
        public static event Action<int, AbilityType, Vector3> Activated;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Activated = null;
            Reset();
        }

        public static void Reset()
        {
            for (int p = 0; p < Players; p++)
            {
                points[p] = StartPoints;
                for (int t = 0; t < AbilityCatalog.TypeCount; t++) cooldowns[p, t] = 0f;
            }
        }

        static bool ValidPlayer(int p) => p >= 0 && p < Players;

        public static float Points(int player) => ValidPlayer(player) ? points[player] : 0f;

        public static float CooldownLeft(int player, AbilityType type) =>
            ValidPlayer(player) ? cooldowns[player, (int)type] : 0f;

        public static bool CanUse(int player, AbilityType type)
        {
            if (!ValidPlayer(player)) return false;
            if (!AbilityCatalog.Has(FactionRoster.Of(player), type)) return false;
            AbilityDefinition def = AbilityCatalog.Get(type);
            return cooldowns[player, (int)type] <= 0f && points[player] >= def.cost;
        }

        /// <summary>Выполнить способность (хост или одиночная игра). Проверяет очки и перезарядку.</summary>
        public static bool TryActivate(int player, AbilityType type, Vector3 position)
        {
            if (!CanUse(player, type)) return false;
            AbilityDefinition def = AbilityCatalog.Get(type);
            points[player] -= def.cost;
            cooldowns[player, (int)type] = def.cooldown;
            SpawnEffect(player, type, position, simulate: true);
            Activated?.Invoke(player, type, position);
            return true;
        }

        /// <summary>
        /// Создать эффект способности. simulate = false — только картинка (клиент сетевой игры):
        /// урон считает хост.
        /// </summary>
        public static void SpawnEffect(int owner, AbilityType type, Vector3 position, bool simulate)
        {
            AbilityDefinition def = AbilityCatalog.Get(type);
            position.y = 0f;
            switch (type)
            {
                case AbilityType.Recon:
                    RevealZone.Add(owner, position, def.radius, def.duration);
                    break;
                case AbilityType.Smoke:
                    SmokeCloud.Spawn(position, def.radius, def.duration);
                    break;
                case AbilityType.Artillery:
                    ArtilleryStrike.Spawn(owner, position, def.radius, def.duration, simulate, ArtilleryStrike.Profile.Standard);
                    break;
                case AbilityType.Precision:
                    ArtilleryStrike.Spawn(owner, position, def.radius, def.duration, simulate, ArtilleryStrike.Profile.Precision);
                    break;
                case AbilityType.Barrage:
                    ArtilleryStrike.Spawn(owner, position, def.radius, def.duration, simulate, ArtilleryStrike.Profile.Barrage);
                    break;
            }
        }

        public static void Tick(float dt, bool simulating)
        {
            for (int p = 0; p < Players; p++)
            {
                for (int t = 0; t < AbilityCatalog.TypeCount; t++)
                    if (cooldowns[p, t] > 0f) cooldowns[p, t] = Mathf.Max(0f, cooldowns[p, t] - dt);
                if (simulating) points[p] = Mathf.Min(MaxPoints, points[p] + PointsPerSecond * dt);
            }
        }

        /// <summary>Награда за уничтожение врага: от 0.25 до 2 очков в зависимости от его цены.</summary>
        public static void OnUnitDied(Unit victim)
        {
            Unit killer = victim.LastAttacker;
            if (killer == null || !ValidPlayer(killer.OwnerId) || killer.OwnerId == victim.OwnerId) return;
            UnitDefinition def = victim.Definition;
            float reward = Mathf.Clamp((def.costSupply + def.costFuel) / 150f, 0.25f, 2f);
            points[killer.OwnerId] = Mathf.Min(MaxPoints, points[killer.OwnerId] + reward);
        }

        public static void WriteState(System.IO.BinaryWriter w)
        {
            for (int p = 0; p < Players; p++)
            {
                w.Write(points[p]);
                for (int t = 0; t < AbilityCatalog.TypeCount; t++) w.Write(cooldowns[p, t]);
            }
        }

        public static void ReadState(System.IO.BinaryReader r)
        {
            for (int p = 0; p < Players; p++)
            {
                points[p] = r.ReadSingle();
                for (int t = 0; t < AbilityCatalog.TypeCount; t++) cooldowns[p, t] = r.ReadSingle();
            }
        }
    }

    /// <summary>Тикает очки и перезарядки, награждает за уничтожение врагов.</summary>
    public class AbilitySystem : MonoBehaviour
    {
        void Awake() => GeneralAbilities.Reset();

        void OnEnable() => Unit.Died += OnUnitDied;
        void OnDisable() => Unit.Died -= OnUnitDied;

        static void OnUnitDied(Unit u)
        {
            if (global::LineOfFire.Network.NetSession.IsSimulating) GeneralAbilities.OnUnitDied(u);
        }

        void Update()
        {
            GeneralAbilities.Tick(Time.deltaTime, global::LineOfFire.Network.NetSession.IsSimulating);
            RevealZone.Tick();
        }
    }
}
