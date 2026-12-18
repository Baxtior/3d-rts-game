using System.Collections.Generic;
using LineOfFire.Units;
using UnityEngine;

namespace LineOfFire.Economy
{
    /// <summary>
    /// Ресурсы игроков.
    /// Снабжение (supply) — основной ресурс: идёт от штаба и захваченных точек, тратится на всё.
    /// Топливо (fuel) — для техники: его возят грузовики со складов в штаб.
    /// </summary>
    public static class PlayerEconomy
    {
        public const int StartSupply = 300;
        public const int StartFuel = 60;

        public class Stock
        {
            public Faction Faction;
            public float Supply;
            public float Fuel;
            /// <summary>Доход снабжения в секунду за последний тик (для интерфейса).</summary>
            public float SupplyIncome;
        }

        static readonly Dictionary<int, Stock> stocks = new Dictionary<int, Stock>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => stocks.Clear();

        public static void Register(int playerId, Faction faction, float supply = StartSupply, float fuel = StartFuel)
        {
            stocks[playerId] = new Stock { Faction = faction, Supply = supply, Fuel = fuel };
        }

        public static Stock Get(int playerId)
        {
            if (!stocks.TryGetValue(playerId, out var s))
            {
                s = new Stock();
                stocks[playerId] = s;
            }
            return s;
        }

        public static IEnumerable<int> Players => stocks.Keys;

        public static bool CanAfford(int playerId, UnitDefinition def) =>
            def != null && Get(playerId).Supply >= def.costSupply && Get(playerId).Fuel >= def.costFuel;

        public static bool TrySpend(int playerId, UnitDefinition def)
        {
            if (!CanAfford(playerId, def)) return false;
            Stock s = Get(playerId);
            s.Supply -= def.costSupply;
            s.Fuel -= def.costFuel;
            return true;
        }

        public static bool TrySpendSupply(int playerId, float amount)
        {
            Stock s = Get(playerId);
            if (s.Supply < amount) return false;
            s.Supply -= amount;
            return true;
        }

        public static void Refund(int playerId, UnitDefinition def)
        {
            if (def == null) return;
            Stock s = Get(playerId);
            s.Supply += def.costSupply;
            s.Fuel += def.costFuel;
        }

        public static void AddSupply(int playerId, float amount) => Get(playerId).Supply += amount;
        public static void AddFuel(int playerId, float amount) => Get(playerId).Fuel += amount;
    }
}
