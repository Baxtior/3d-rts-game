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

        public WeaponStats Clone() => (WeaponStats)MemberwiseClone();
    }

    /// <summary>
    /// Описание типа юнита. Пока задаётся в коде (UnitCatalog), позже станет ScriptableObject,
    /// чтобы баланс правился в редакторе без программирования.
    /// </summary>
    [Serializable]
    public class UnitDefinition
    {
        public string displayName = "Стрелок";
        public bool isVehicle;
        public bool isArmored;
        [Tooltip("Медик: поднимает раненых своей стороны")] public bool isMedic;
        [Tooltip("Сколько пехотинцев везёт (0 — не транспорт)")] public int transportCapacity;
        public float maxHealth = 100f;
        [Tooltip("Дальность обзора, м")] public float sightRange = 60f;
        [Tooltip("Высота глаз / прицела, м")] public float eyeHeight = 1.6f;
        public float speed = 4.5f;
        public float radius = 0.4f;
        public float height = 1.8f;
        public WeaponStats weapon = new WeaponStats();
    }

    /// <summary>Каталог юнитов прототипа. Цифры — стартовый баланс, их будем крутить на плейтестах.</summary>
    public static class UnitCatalog
    {
        public static UnitDefinition Rifleman => new UnitDefinition
        {
            displayName = "Стрелок",
            maxHealth = 100f,
            sightRange = 60f,
            weapon = new WeaponStats
            {
                name = "Автомат", range = 50f, damage = 25f, burstSize = 3,
                shotInterval = 0.12f, burstPause = 1.6f, accuracy = 0.5f, moveAccuracy = 0.5f, vsArmor = 0.02f,
                suppression = 6f
            }
        };

        public static UnitDefinition MachineGunner => new UnitDefinition
        {
            displayName = "Пулемётчик",
            maxHealth = 100f,
            sightRange = 60f,
            speed = 3.8f,
            weapon = new WeaponStats
            {
                name = "Пулемёт", range = 70f, damage = 18f, burstSize = 8,
                shotInterval = 0.09f, burstPause = 2.2f, accuracy = 0.35f, moveAccuracy = 0.15f, vsArmor = 0.05f,
                suppression = 12f
            }
        };

        /// <summary>Гранатомётчик: против техники и укреплений, по пехоте почти бесполезен.</summary>
        public static UnitDefinition AntiTank => new UnitDefinition
        {
            displayName = "Гранатомётчик",
            maxHealth = 100f,
            sightRange = 55f,
            speed = 4.2f,
            weapon = new WeaponStats
            {
                name = "РПГ", range = 45f, damage = 60f, burstSize = 1,
                shotInterval = 0.1f, burstPause = 7f, accuracy = 0.4f, moveAccuracy = 0.1f,
                vsArmor = 4f, // 60 × 4 = 240 по броне
                suppression = 25f,
                tracerColor = new Color(1f, 0.95f, 0.8f)
            }
        };

        public static UnitDefinition Medic => new UnitDefinition
        {
            displayName = "Медик",
            isMedic = true,
            maxHealth = 100f,
            sightRange = 55f,
            speed = 5f,
            weapon = new WeaponStats
            {
                name = "Пистолет", range = 25f, damage = 15f, burstSize = 2,
                shotInterval = 0.3f, burstPause = 1.5f, accuracy = 0.4f, moveAccuracy = 0.4f, vsArmor = 0f,
                suppression = 2f
            }
        };

        public static UnitDefinition Apc => new UnitDefinition
        {
            displayName = "БТР",
            isVehicle = true,
            isArmored = true,
            transportCapacity = 6,
            maxHealth = 600f,
            sightRange = 50f,
            eyeHeight = 2.4f,
            speed = 9f,
            radius = 1.8f,
            height = 2.4f,
            weapon = new WeaponStats
            {
                name = "Автоматическая пушка 30 мм", range = 80f, damage = 45f, burstSize = 3,
                shotInterval = 0.3f, burstPause = 2.5f, accuracy = 0.45f, moveAccuracy = 0.8f, vsArmor = 0.6f,
                suppression = 22f,
                tracerColor = new Color(1f, 0.55f, 0.2f)
            }
        };
    }
}
