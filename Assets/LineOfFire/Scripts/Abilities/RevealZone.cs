using System.Collections.Generic;
using UnityEngine;

namespace LineOfFire.Abilities
{
    /// <summary>
    /// Зона разведки с воздуха: на время открывает круг для игрока-владельца.
    /// Её учитывают VisibilitySystem (кого видно) и FogOfWarOverlay (затемнение карты).
    /// </summary>
    public static class RevealZone
    {
        public struct Zone
        {
            public int Owner;
            public Vector3 Center;
            public float Radius;
            public float EndTime;
        }

        static readonly List<Zone> zones = new List<Zone>();

        public static IReadOnlyList<Zone> All => zones;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => zones.Clear();

        public static void Add(int owner, Vector3 center, float radius, float duration) =>
            zones.Add(new Zone { Owner = owner, Center = center, Radius = radius, EndTime = Time.time + duration });

        public static void Tick() => zones.RemoveAll(z => Time.time >= z.EndTime);

        /// <summary>Точка открыта разведкой для игрока.</summary>
        public static bool IsRevealed(int owner, Vector3 position)
        {
            foreach (Zone z in zones)
            {
                if (z.Owner != owner) continue;
                float dx = position.x - z.Center.x, dz = position.z - z.Center.z;
                if (dx * dx + dz * dz <= z.Radius * z.Radius) return true;
            }
            return false;
        }
    }
}
