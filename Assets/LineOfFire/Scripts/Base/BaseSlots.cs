using System.Collections.Generic;
using LineOfFire.Units;
using UnityEngine;

namespace LineOfFire.Base
{
    /// <summary>
    /// Места построек внутри военной базы штаба: казарма и завод стоят только там, каждая на своём месте.
    /// Места задаёт BaseCompound при постройке карты (одинаково у хоста и клиента).
    /// </summary>
    public static class BaseSlots
    {
        public struct Slot
        {
            public Vector3 hq;       // штаб, к базе которого относится место
            public string key;       // какая постройка
            public Vector3 position; // центр на земле
            public float yaw;        // поворот постройки, градусы
        }

        const float Tolerance = 0.5f;
        static readonly List<Slot> slots = new List<Slot>();

        public static void Clear() => slots.Clear();

        public static void Add(Vector3 hq, string key, Vector3 position, float yaw)
        {
            hq.y = 0f;
            position.y = 0f;
            slots.Add(new Slot { hq = hq, key = key, position = position, yaw = yaw });
        }

        /// <summary>Есть ли у этой постройки своё место в базе (тогда в другом месте её не построить).</summary>
        public static bool HasSlot(string key)
        {
            foreach (Slot s in slots) if (s.key == key) return true;
            return false;
        }

        /// <summary>Место постройки <paramref name="key"/> в базе штаба <paramref name="hq"/>.</summary>
        public static bool TryGet(Vector3 hq, string key, out Slot slot)
        {
            hq.y = 0f;
            foreach (Slot s in slots)
            {
                if (s.key != key) continue;
                if ((s.hq - hq).sqrMagnitude > 4f) continue;
                slot = s;
                return true;
            }
            slot = default;
            return false;
        }

        /// <summary>Место постройки в базе штаба игрока.</summary>
        public static bool TryGetForPlayer(int player, string key, out Slot slot)
        {
            Unit hq = StructureUtil.FindHeadquarters(player);
            if (hq != null) return TryGet(hq.transform.position, key, out slot);
            slot = default;
            return false;
        }

        /// <summary>Совпадает ли точка с местом постройки (с допуском на передачу по сети).</summary>
        public static bool Matches(Slot slot, Vector3 position)
        {
            position.y = 0f;
            return (slot.position - position).sqrMagnitude <= Tolerance * Tolerance;
        }
    }
}
