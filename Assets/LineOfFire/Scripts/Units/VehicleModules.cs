using LineOfFire.Core;
using UnityEngine;

namespace LineOfFire.Units
{
    public enum ModuleState { Ok, Damaged, Destroyed }

    /// <summary>
    /// Броня по сторонам и модули техники.
    /// Лоб держит удар лучше всего, корма — хуже всего.
    /// Сильные попадания могут повредить ходовую (машина медленнее, потом обездвижена)
    /// и орудие (стреляет реже и хуже, потом молчит).
    /// </summary>
    [RequireComponent(typeof(Unit))]
    public class VehicleModules : MonoBehaviour
    {
        public const float FrontMultiplier = 0.6f;
        public const float SideMultiplier = 1f;
        public const float RearMultiplier = 1.5f;
        const float HeavyHitThreshold = 30f;
        const float MobilityHitChance = 0.2f;
        const float WeaponHitChance = 0.15f;

        public ModuleState Mobility { get; private set; } = ModuleState.Ok;
        public ModuleState Weapon { get; private set; } = ModuleState.Ok;

        public bool IsFullyOperational => Mobility == ModuleState.Ok && Weapon == ModuleState.Ok;

        public float SpeedFactor => Mobility == ModuleState.Ok ? 1f : Mobility == ModuleState.Damaged ? 0.5f : 0f;
        public float AccuracyFactor => Weapon == ModuleState.Ok ? 1f : 0.6f;
        public float ReloadFactor => Weapon == ModuleState.Ok ? 1f : 2f;
        public bool CanFire => Weapon != ModuleState.Destroyed;

        /// <summary>Множитель урона в зависимости от того, в какой борт пришёл выстрел.</summary>
        public static float ArmorFacingMultiplier(Unit vehicle, Vector3 shooterPosition)
        {
            Vector3 toShooter = shooterPosition - vehicle.transform.position;
            toShooter.y = 0f;
            if (toShooter.sqrMagnitude < 0.01f) return SideMultiplier;
            float dot = Vector3.Dot(vehicle.transform.forward, toShooter.normalized);
            if (dot > 0.5f) return FrontMultiplier;
            if (dot < -0.5f) return RearMultiplier;
            return SideMultiplier;
        }

        public static string FacingName(Unit vehicle, Vector3 shooterPosition)
        {
            float m = ArmorFacingMultiplier(vehicle, shooterPosition);
            return m < 1f ? "лоб" : m > 1f ? "корма" : "борт";
        }

        /// <summary>Вызывается после попадания с итоговым уроном.</summary>
        public void OnHit(float damage)
        {
            if (damage < HeavyHitThreshold) return;
            if (SimRandom.Chance(MobilityHitChance)) Mobility = Worsen(Mobility);
            if (SimRandom.Chance(WeaponHitChance)) Weapon = Worsen(Weapon);
        }

        static ModuleState Worsen(ModuleState s) => s == ModuleState.Ok ? ModuleState.Damaged : ModuleState.Destroyed;

        public string StatusText()
        {
            if (IsFullyOperational) return null;
            string mobility = Mobility == ModuleState.Damaged ? "ходовая повреждена"
                            : Mobility == ModuleState.Destroyed ? "обездвижен" : null;
            string weapon = Weapon == ModuleState.Damaged ? "орудие повреждено"
                          : Weapon == ModuleState.Destroyed ? "орудие уничтожено" : null;
            if (mobility != null && weapon != null) return mobility + ", " + weapon;
            return mobility ?? weapon;
        }
    }
}
