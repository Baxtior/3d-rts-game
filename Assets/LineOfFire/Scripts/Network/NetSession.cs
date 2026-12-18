using UnityEngine;

namespace LineOfFire.Network
{
    public enum NetMode
    {
        Offline,
        Host,
        Client
    }

    /// <summary>
    /// Режим текущего боя.
    ///
    /// Схема сети — "авторитетный хост":
    /// - хост (игрок 0) ведёт всю симуляцию: движение, стрельбу, экономику;
    /// - клиент (игрок 1) отправляет хосту только приказы и 10 раз в секунду получает состояние боя.
    /// Клиент свою симуляцию не ведёт, он только показывает то, что прислал хост.
    ///
    /// Почему не "lockstep" (оба считают одно и то же): навигация Unity (NavMeshAgent) и физика
    /// не гарантируют одинаковый результат на разных компьютерах, и бой бы рассинхронизировался.
    /// </summary>
    public static class NetSession
    {
        public const int DefaultPort = 7777;
        public const int HostPlayerId = 0;
        public const int ClientPlayerId = 1;

        public static NetMode Mode { get; private set; } = NetMode.Offline;

        /// <summary>Ведёт ли этот компьютер симуляцию боя (одиночная игра или хост).</summary>
        public static bool IsSimulating => Mode != NetMode.Client;

        public static bool IsClient => Mode == NetMode.Client;
        public static bool IsHost => Mode == NetMode.Host;

        /// <summary>Соединение с другим игроком (null в одиночной игре).</summary>
        public static NetConnection Connection { get; private set; }

        public static int LocalPlayerId => Mode == NetMode.Client ? ClientPlayerId : HostPlayerId;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            Mode = NetMode.Offline;
            Connection = null;
        }

        public static void Begin(NetMode mode, NetConnection connection)
        {
            Mode = mode;
            Connection = connection;
        }

        public static void Shutdown()
        {
            Connection?.Close();
            Connection = null;
            Mode = NetMode.Offline;
        }
    }
}
