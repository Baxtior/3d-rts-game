using System;
using UnityEngine;

namespace LineOfFire.Units
{
    /// <summary>Характеристики оружия.</summary>
    [Serializable]
    public class WeaponStats
    {
        public string name = "Автомат";
        [Tooltip("Дальность стрельбы, м")] public float range = 50f;
        [Tooltip("Урон за попадание")] public float damage = 25f;
        [Tooltip("Выстрелов в очереди")] public int burstSize = 3;
        [Tooltip("Пауза между выстрелами в очереди, с")] public float shotInterval = 0.15f;
        [Tooltip("Пауза между очередями, с")] public float burstPause = 1.6f;
        [Tooltip("Шанс попадания вблизи, 0..1")] public float accuracy = 0.55f;
        [Tooltip("Множитель точности при стрельбе на ходу")] public float moveAccuracy = 0.5f;
        [Tooltip("Множитель урона по бронированной цели")] public float vsArmor = 0.02f;
        [Tooltip("Подавление цели за выстрел (из 100)")] public float suppression = 6f;
        public Color tracerColor = new Color(1f, 0.85f, 0.4f);
        [Tooltip("Может сбивать дроны")] public bool antiAir;
        [Tooltip("Камикадзе: выстрел — это подрыв самого юнита")] public bool kamikaze;
        [Tooltip("Радиус осколков подрыва, м")] public float blastRadius;

        public WeaponStats Clone() => (WeaponStats)MemberwiseClone();
    }

    /// <summary>
    /// Описание типа юнита. Пока задаётся в коде (UnitCatalog), позже станет ScriptableObject,
    /// чтобы баланс правился в редакторе без программирования.
    /// </summary>
    [Serializable]
    public class UnitDefinition
    {
        [Tooltip("Ключ типа для приказов и найма, например rifleman")] public string key = "rifleman";
        public string displayName = "Стрелок";
        public bool isVehicle;
        [Tooltip("Постройка: не двигается, строится, может производить юнитов")] public bool isStructure;
        [Tooltip("Грузовик снабжения: сам возит топливо со склада в штаб")] public bool isTruck;
        public bool isArmored;
        [Tooltip("Медик: поднимает раненых своей стороны")] public bool isMedic;
        [Tooltip("Инженер: роет окопы")] public bool isEngineer;
        [Tooltip("Скорость работы инженера (рытьё окопа), 1 — обычная")] public float workRate = 1f;
        [Tooltip("Доля входящего урона: 0.8 — бронежилет снимает 20%")] public float damageTaken = 1f;
        /// <summary>Фракционные правки уже применены (см. FactionRoster).</summary>
        [System.NonSerialized] public bool factionApplied;
        [Tooltip("Сколько пехотинцев везёт (0 — не транспорт)")] public int transportCapacity;
        [Tooltip("Дрон: летает над картой, сбить его может только оружие ПВО")] public bool isDrone;
        [Tooltip("Вертолёт: летает как дрон, но РЭБ его не глушит")] public bool isHelicopter;
        [Tooltip("Высота полёта дрона, м")] public float flightHeight;
        [Tooltip("Заряд батареи дрона, с (0 — без ограничения)")] public float batterySeconds;
        [Tooltip("Радиус РЭБ: глушит вражеские дроны (0 — нет)")] public float ewRadius;
        public float maxHealth = 100f;
        [Tooltip("Дальность обзора, м")] public float sightRange = 60f;
        [Tooltip("Высота глаз / прицела, м")] public float eyeHeight = 1.6f;
        public float speed = 4.5f;
        [Header("Физика")]
        [Tooltip("Боевая масса, кг (у пехоты — сам боец без снаряжения)")] public float massKg = 80f;
        [Tooltip("Вес снаряжения бойца, кг: оружие, боекомплект, броня")] public float loadKg;
        [Tooltip("Мощность двигателя, кВт (техника)")] public float enginePowerKw;
        [Tooltip("Гусеничная: разворачивается на месте")] public bool tracked;
        [Tooltip("Радиус разворота колёсной машины, м")] public float turnRadius = 12f;
        [Tooltip("Реальные габариты (ширина, высота, длина), м: коллайдер, рамка выделения, давка")]
        public Vector3 bodySize = new Vector3(0.6f, 1.8f, 0.4f);
        [Tooltip("Радиус навигации, м: половина реальной ширины")] public float radius = 0.3f;
        [Tooltip("Реальная высота, м")] public float height = 1.8f;
        public WeaponStats weapon = new WeaponStats();

        [Header("Экономика")]
        public int costSupply;
        public int costFuel;
        [Tooltip("Время найма или постройки, с")] public float buildTime = 10f;
        [Tooltip("Размер постройки (ширина, высота, глубина), м")] public Vector3 footprint = new Vector3(10f, 5f, 10f);
        [Tooltip("Кого нанимает эта постройка (ключи)")] public string[] produces = Array.Empty<string>();
        [Tooltip("Что можно строить из этой постройки (ключи)")] public string[] builds = Array.Empty<string>();

        public bool IsInfantry => !isVehicle && !isStructure && !isDrone;
        public bool HasWeapon => weapon != null && weapon.range > 0f;
    }

    /// <summary>Каталог юнитов прототипа. Цифры — стартовый баланс, их будем крутить на плейтестах.</summary>
    public static class UnitCatalog
    {
        /// <summary>Все ключи каталога.</summary>
        public static readonly string[] Keys =
            { "rifleman", "mg", "at", "medic", "engineer", "apc", "tank", "truck", "recon_drone", "fpv", "ew",
              "heli", "hq", "barracks", "factory" };

        /// <summary>Новое описание по ключу (каждый вызов — новый объект).</summary>
        /// <summary>Описание юнита в версии фракции: свой состав, цены и сильные стороны.</summary>
        public static UnitDefinition Get(string key, Faction faction)
        {
            UnitDefinition def = Get(key);
            if (def != null) FactionRoster.Apply(def, faction);
            return def;
        }

        /// <summary>Описание юнита в версии фракции этого игрока.</summary>
        public static UnitDefinition ForPlayer(int playerId, string key) =>
            Get(key, FactionRoster.Of(playerId));

        public static UnitDefinition Get(string key)
        {
            switch (key)
            {
                case "rifleman": return Rifleman;
                case "mg": return MachineGunner;
                case "at": return AntiTank;
                case "medic": return Medic;
                case "engineer": return Engineer;
                case "apc": return Apc;
                case "tank": return Tank;
                case "truck": return Truck;
                case "recon_drone": return ReconDrone;
                case "fpv": return FpvDrone;
                case "ew": return EwStation;
                case "heli": return Helicopter;
                case "hq": return Headquarters;
                case "barracks": return Barracks;
                case "factory": return Factory;
                default: return null;
            }
        }

        static WeaponStats NoWeapon => new WeaponStats { name = "Нет", range = 0f, damage = 0f, suppression = 0f };

        public static UnitDefinition Rifleman => new UnitDefinition
        {
            key = "rifleman",
            displayName = "Стрелок",
            costSupply = 60, buildTime = 8f,
            maxHealth = 100f,
            sightRange = 60f,
            speed = UnitPhysics.InfantrySpeed(25f),
            loadKg = 25f,
            weapon = new WeaponStats
            {
                name = "Автомат", range = 50f, damage = 25f, burstSize = 3,
                shotInterval = 0.12f, burstPause = 1.6f, accuracy = 0.5f, moveAccuracy = 0.5f, vsArmor = 0.02f,
                suppression = 6f
            }
        };

        public static UnitDefinition MachineGunner => new UnitDefinition
        {
            key = "mg",
            displayName = "Пулемётчик",
            costSupply = 90, buildTime = 10f,
            maxHealth = 100f,
            sightRange = 60f,
            speed = UnitPhysics.InfantrySpeed(36f),
            loadKg = 36f,
            weapon = new WeaponStats
            {
                name = "Пулемёт", range = 70f, damage = 18f, burstSize = 8,
                shotInterval = 0.09f, burstPause = 2.2f, accuracy = 0.35f, moveAccuracy = 0.15f, vsArmor = 0.05f,
                suppression = 12f, antiAir = true
            }
        };

        /// <summary>Гранатомётчик: против техники и укреплений, по пехоте почти бесполезен.</summary>
        public static UnitDefinition AntiTank => new UnitDefinition
        {
            key = "at",
            displayName = "Гранатомётчик",
            costSupply = 110, buildTime = 12f,
            maxHealth = 100f,
            sightRange = 55f,
            speed = UnitPhysics.InfantrySpeed(32f),
            loadKg = 32f,
            weapon = new WeaponStats
            {
                name = "РПГ", range = 45f, damage = 60f, burstSize = 1,
                shotInterval = 0.1f, burstPause = 7f, accuracy = 0.4f, moveAccuracy = 0.1f,
                vsArmor = 4f, // 60 × 4 = 240 по броне
                suppression = 25f,
                tracerColor = new Color(1f, 0.95f, 0.8f)
            }
        };

        /// <summary>Инженер: роет окопы. Вооружён карабином, но в бою слабее стрелка.</summary>
        public static UnitDefinition Engineer => new UnitDefinition
        {
            key = "engineer",
            displayName = "Инженер",
            costSupply = 80, buildTime = 10f,
            isEngineer = true,
            maxHealth = 100f,
            sightRange = 55f,
            speed = UnitPhysics.InfantrySpeed(30f),
            loadKg = 30f,
            weapon = new WeaponStats
            {
                name = "Карабин", range = 35f, damage = 18f, burstSize = 2,
                shotInterval = 0.25f, burstPause = 1.6f, accuracy = 0.45f, moveAccuracy = 0.45f, vsArmor = 0f,
                suppression = 4f
            }
        };

        public static UnitDefinition Medic => new UnitDefinition
        {
            key = "medic",
            displayName = "Медик",
            costSupply = 70, buildTime = 8f,
            isMedic = true,
            maxHealth = 100f,
            sightRange = 55f,
            speed = UnitPhysics.InfantrySpeed(22f),
            loadKg = 22f,
            weapon = new WeaponStats
            {
                name = "Пистолет", range = 25f, damage = 15f, burstSize = 2,
                shotInterval = 0.3f, burstPause = 1.5f, accuracy = 0.4f, moveAccuracy = 0.4f, vsArmor = 0f,
                suppression = 2f
            }
        };

        /// <summary>
        /// Основной танк: толстая броня, мощное орудие против техники и укреплений,
        /// но редкие выстрелы и десанта нет. Пехоте с гранатомётами в лоб он не по зубам — заходите с борта и кормы.
        /// </summary>
        public static UnitDefinition Tank => new UnitDefinition
        {
            key = "tank",
            displayName = "Танк",
            costSupply = 400, costFuel = 150, buildTime = 35f,
            isVehicle = true,
            isArmored = true,
            maxHealth = 1400f,
            sightRange = 55f,
            eyeHeight = 2.6f,
            speed = 6.5f,
            massKg = 46000f, enginePowerKw = 920f, tracked = true,
            bodySize = new Vector3(3.6f, 2.2f, 7.0f), // Т-80: 7,0 x 3,6 x 2,2 м без ствола
            radius = 1.8f,
            height = 2.2f,
            weapon = new WeaponStats
            {
                name = "Пушка 125 мм", range = 90f, damage = 260f, burstSize = 1,
                shotInterval = 0.1f, burstPause = 6f, accuracy = 0.6f, moveAccuracy = 0.35f, vsArmor = 1f,
                suppression = 45f,
                tracerColor = new Color(1f, 0.9f, 0.5f)
            }
        };

        public static UnitDefinition Apc => new UnitDefinition
        {
            key = "apc",
            displayName = "БТР",
            costSupply = 250, costFuel = 80, buildTime = 25f,
            isVehicle = true,
            isArmored = true,
            transportCapacity = 6,
            maxHealth = 600f,
            sightRange = 50f,
            eyeHeight = 2.4f,
            speed = 9f,
            massKg = 13600f, enginePowerKw = 191f, turnRadius = 13f,
            bodySize = new Vector3(2.9f, 2.5f, 7.65f), // БТР-80: 7,65 x 2,9 x 2,5 м
            radius = 1.45f,
            height = 2.5f,
            weapon = new WeaponStats
            {
                name = "Автоматическая пушка 30 мм", range = 80f, damage = 45f, burstSize = 3,
                shotInterval = 0.3f, burstPause = 2.5f, accuracy = 0.45f, moveAccuracy = 0.8f, vsArmor = 0.6f,
                suppression = 22f, antiAir = true,
                tracerColor = new Color(1f, 0.55f, 0.2f)
            }
        };
    
        public static UnitDefinition Truck => new UnitDefinition
        {
            key = "truck",
            displayName = "Грузовик",
            isVehicle = true,
            isTruck = true,
            costSupply = 80, buildTime = 10f,
            maxHealth = 250f,
            sightRange = 40f,
            eyeHeight = 2.4f,
            speed = 8f,
            massKg = 13200f, enginePowerKw = 176f, turnRadius = 11f,
            bodySize = new Vector3(2.5f, 2.9f, 7.3f), // Урал-4320: 7,4 x 2,5 x 2,9 м
            radius = 1.25f,
            height = 2.9f,
            weapon = NoWeapon
        };

        // ---------- Дроны и РЭБ ----------

        /// <summary>
        /// Разведдрон: безоружный, летит высоко и видит поверх домов. Сбить его могут только пулемёты
        /// и пушки БТР, а заглушить — станция РЭБ. Батарея садится, и дрон падает.
        /// </summary>
        public static UnitDefinition ReconDrone => new UnitDefinition
        {
            key = "recon_drone",
            displayName = "Разведдрон",
            isDrone = true,
            costSupply = 120, buildTime = 15f,
            maxHealth = 60f,
            sightRange = 70f, // плюс бонус высоты
            eyeHeight = 0.3f,
            flightHeight = 22f,
            batterySeconds = 150f,
            speed = 14f,
            massKg = 4f,
            bodySize = new Vector3(0.8f, 0.25f, 0.8f), // квадрокоптер-разведчик, размах 0,8 м
            radius = 0.4f,
            height = 0.25f,
            weapon = NoWeapon
        };

        /// <summary>
        /// FPV-дрон камикадзе: летит низко, сам находит вражескую технику и взрывается на ней.
        /// Дешёвый ответ на танк, но беззащитен перед пулемётом и РЭБ.
        /// </summary>
        public static UnitDefinition FpvDrone => new UnitDefinition
        {
            key = "fpv",
            displayName = "FPV-дрон",
            isDrone = true,
            costSupply = 60, buildTime = 8f,
            maxHealth = 30f,
            sightRange = 45f,
            eyeHeight = 0.2f,
            flightHeight = 6f,
            batterySeconds = 90f,
            speed = 18f,
            massKg = 1.2f,
            bodySize = new Vector3(0.35f, 0.15f, 0.42f), // FPV 7 дюймов с выстрелом РПГ
            radius = 0.2f,
            height = 0.15f,
            weapon = new WeaponStats
            {
                name = "Заряд", range = 9f, // дрон на высоте 6 м: 9 м до цели — это почти над ней
                damage = 90f, burstSize = 1,
                shotInterval = 0.1f, burstPause = 1f, accuracy = 0.85f, moveAccuracy = 1f,
                vsArmor = 4f, // 90 × 4 = 360 по броне, в корму ещё больше
                suppression = 40f, kamikaze = true, blastRadius = 5f,
                tracerColor = new Color(1f, 0.6f, 0.2f)
            }
        };

        /// <summary>Станция РЭБ на шасси грузовика: глушит вражеские дроны в радиусе, сама безоружна.</summary>
        public static UnitDefinition EwStation => new UnitDefinition
        {
            key = "ew",
            displayName = "Станция РЭБ",
            isVehicle = true,
            isArmored = true,
            costSupply = 300, costFuel = 60, buildTime = 25f,
            maxHealth = 450f,
            sightRange = 45f,
            eyeHeight = 2.6f,
            speed = 7f,
            massKg = 15000f, enginePowerKw = 176f, turnRadius = 12f,
            bodySize = new Vector3(2.5f, 3.4f, 8.5f), // станция РЭБ на шасси КамАЗ
            radius = 1.25f,
            height = 3.4f,
            ewRadius = 60f,
            weapon = NoWeapon
        };

        // ---------- Постройки ----------

        /// <summary>
        /// Многоцелевой вертолёт (пока упрощённо): летит на 30 м, выше деревьев и домов,
        /// с бортовым пулемётом. Сбить его может только оружие ПВО (пулемёты, пушки БТР), РЭБ не действует.
        /// Пока только на старте, не нанимается.
        /// </summary>
        public static UnitDefinition Helicopter => new UnitDefinition
        {
            key = "heli",
            displayName = "Вертолёт",
            isDrone = true,
            isHelicopter = true,
            costSupply = 600, costFuel = 150, buildTime = 40f,
            maxHealth = 700f,
            sightRange = 90f,
            eyeHeight = 1f,
            flightHeight = 30f,
            speed = 30f,
            massKg = 9900f,
            bodySize = new Vector3(3f, 4f, 16f), // UH-60: фюзеляж 15,3 м, высота с винтом 5,1 м
            radius = 1.5f,
            height = 4f,
            weapon = new WeaponStats
            {
                name = "Бортовой пулемёт", range = 80f, damage = 20f, burstSize = 10,
                shotInterval = 0.06f, burstPause = 1.8f, accuracy = 0.35f, moveAccuracy = 0.3f, vsArmor = 0.05f,
                suppression = 16f, antiAir = true
            }
        };

        public static UnitDefinition Headquarters => new UnitDefinition
        {
            key = "hq",
            displayName = "Штаб",
            isStructure = true,
            isArmored = true,
            maxHealth = 2500f,
            sightRange = 45f,
            eyeHeight = 5f,
            buildTime = 60f,
            footprint = new Vector3(10f, 8f, 6f), // командный пункт Military_Outpost в реальном размере
            produces = new[] { "truck", "recon_drone" },
            builds = new[] { "barracks", "factory" },
            weapon = NoWeapon
        };

        public static UnitDefinition Barracks => new UnitDefinition
        {
            key = "barracks",
            displayName = "Казарма",
            isStructure = true,
            isArmored = true,
            costSupply = 150, buildTime = 20f,
            maxHealth = 1200f,
            sightRange = 35f,
            eyeHeight = 4f,
            footprint = new Vector3(8.5f, 3f, 6f), // место в базе штаба 8,8 x 6,9 м
            produces = new[] { "rifleman", "mg", "at", "medic", "engineer", "fpv" },
            weapon = NoWeapon
        };

        public static UnitDefinition Factory => new UnitDefinition
        {
            key = "factory",
            displayName = "Завод техники",
            isStructure = true,
            isArmored = true,
            costSupply = 300, buildTime = 30f,
            maxHealth = 1500f,
            sightRange = 35f,
            eyeHeight = 6f,
            footprint = new Vector3(10.3f, 4f, 9.3f), // гараж из набора военной базы в реальном размере
            produces = new[] { "apc", "tank", "ew" },
            weapon = NoWeapon
        };
    }
}
