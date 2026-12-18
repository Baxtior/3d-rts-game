using UnityEngine;

namespace LineOfFire.Core
{
    /// <summary>
    /// Генератор случайных чисел для симуляции боя с фиксированным зерном.
    /// Не используем UnityEngine.Random в логике боя: для игры по сети оба компьютера
    /// должны получать одинаковые "случайные" числа в одинаковом порядке.
    /// </summary>
    public static class SimRandom
    {
        public const int DefaultSeed = 20261218;
        static System.Random rng = new System.Random(DefaultSeed);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => rng = new System.Random(DefaultSeed);

        public static void Reset(int seed) => rng = new System.Random(seed);

        /// <summary>Число от 0 (включительно) до 1 (не включительно).</summary>
        public static float Value() => (float)rng.NextDouble();

        public static bool Chance(float probability) => Value() < probability;
    }
}
