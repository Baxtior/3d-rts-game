using System.Collections.Generic;
using LineOfFire.Economy;
using LineOfFire.Units;
using UnityEngine;

namespace LineOfFire.Base
{
    /// <summary>
    /// Условия победы. Игрок проигрывает, если потерял штаб.
    /// Второй путь к победе — удерживать большинство точек снабжения 5 минут подряд.
    /// </summary>
    public class BattleRules : MonoBehaviour
    {
        public const float DominationTime = 300f;

        static BattleRules instance;

        readonly List<int> players = new List<int>();
        readonly Dictionary<int, float> domination = new Dictionary<int, float>();

        public static int WinnerId { get; private set; } = -1;
        public static bool IsOver => WinnerId >= 0;
        public static string Reason { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            instance = null;
            WinnerId = -1;
            Reason = null;
        }

        public void Init(params int[] playerIds)
        {
            instance = this;
            players.Clear();
            players.AddRange(playerIds);
            WinnerId = -1;
            Reason = null;
        }

        /// <summary>Сколько секунд игрок уже удерживает большинство точек (0, если не удерживает).</summary>
        public static float DominationSeconds(int playerId) =>
            instance != null && instance.domination.TryGetValue(playerId, out float t) ? t : 0f;

        public static int PointsNeeded => CapturePoint.All.Count / 2 + 1;

        void Update()
        {
            if (!global::LineOfFire.Network.NetSession.IsSimulating) return;
            if (IsOver || players.Count < 2) return;

            // 1. Потеря штаба. Недостроенный штаб тоже считается.
            int alive = 0, last = -1;
            foreach (int p in players)
            {
                if (HasHeadquarters(p))
                {
                    alive++;
                    last = p;
                }
            }
            if (alive == 1)
            {
                Finish(last, "штаб противника уничтожен");
                return;
            }

            // 2. Удержание большинства точек.
            if (CapturePoint.All.Count == 0) return;
            foreach (int p in players)
            {
                float t = CapturePoint.CountOwnedBy(p) >= PointsNeeded
                    ? DominationSeconds(p) + Time.deltaTime
                    : 0f;
                domination[p] = t;
                if (t >= DominationTime)
                {
                    Finish(p, "точки снабжения удержаны");
                    return;
                }
            }
        }

        /// <summary>Клиент сетевой игры: итог боя и таймеры удержания приходят от хоста.</summary>
        public static void ApplyNetState(int winnerId, string reason, int playerId, float dominationSeconds)
        {
            WinnerId = winnerId;
            Reason = string.IsNullOrEmpty(reason) ? null : reason;
            if (instance != null) instance.domination[playerId] = dominationSeconds;
        }

        static bool HasHeadquarters(int playerId)
        {
            foreach (Unit u in Unit.All)
                if (u.OwnerId == playerId && u.IsAlive && u.Definition.key == "hq") return true;
            return false;
        }

        static void Finish(int winner, string reason)
        {
            WinnerId = winner;
            Reason = reason;
        }
    }
}
