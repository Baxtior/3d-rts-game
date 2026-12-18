using LineOfFire.Base;
using UnityEngine;

namespace LineOfFire.Economy
{
    /// <summary>Раз в секунду начисляет снабжение: от штаба и от каждой своей точки.</summary>
    public class EconomySystem : MonoBehaviour
    {
        public const float HeadquartersSupplyPerSecond = 1.5f;
        const float TickInterval = 1f;

        float timer;

        void Update()
        {
            if (!global::LineOfFire.Network.NetSession.IsSimulating) return;
            timer -= Time.deltaTime;
            if (timer > 0f) return;
            timer = TickInterval;

            foreach (int player in PlayerEconomy.Players)
            {
                float income = 0f;
                if (StructureUtil.FindHeadquarters(player) != null) income += HeadquartersSupplyPerSecond;
                income += CapturePoint.CountOwnedBy(player) * CapturePoint.SupplyPerSecond;

                var stock = PlayerEconomy.Get(player);
                stock.Supply += income * TickInterval;
                stock.SupplyIncome = income;
            }
        }
    }
}
