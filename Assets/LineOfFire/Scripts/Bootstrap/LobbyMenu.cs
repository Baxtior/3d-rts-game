using System;
using System.IO;
using System.Threading.Tasks;
using LineOfFire.AI;
using LineOfFire.Network;
using LineOfFire.UI;
using LineOfFire.Units;
using UnityEngine;

namespace LineOfFire.Bootstrap
{
    /// <summary>
    /// Меню перед боем (временное, на OnGUI): одиночная игра против ИИ, создать сетевую игру или подключиться по IP.
    /// </summary>
    public class LobbyMenu : MonoBehaviour
    {
        const string IpPrefsKey = "LineOfFire.LastHostIp";

        enum State
        {
            Menu,
            Hosting,
            Connecting,
            WaitingStart,
            Error
        }

        TestBattleBootstrap bootstrap;
        State state = State.Menu;
        string ip = "127.0.0.1";
        string message = "";
        NetListener listener;
        NetConnection connection;
        Task<NetConnection> connectTask;
        GUIStyle title;
        GUIStyle text;
        GUIStyle button;
        GUIStyle field;
        int stylesVersion = -1;

        public void Init(TestBattleBootstrap owner)
        {
            bootstrap = owner;
            ip = PlayerPrefs.GetString(IpPrefsKey, ip);
            // Сетевая игра не должна замирать, когда окно не в фокусе (второй игрок на том же ПК).
            Application.runInBackground = true;
        }

        void Update()
        {
            UIScale.HandleInput();
            switch (state)
            {
                case State.Hosting:
                    if (listener.Error != null) ShowError("Не удалось принять подключение: " + listener.Error);
                    else if (listener.Accepted != null)
                    {
                        NetConnection conn = listener.Accepted;
                        listener.Stop();
                        conn.Send(MessageType.Start, w => w.Write(NetProtocolInfo.Version));
                        Begin(NetMode.Host, conn);
                    }
                    break;

                case State.Connecting:
                    if (!connectTask.IsCompleted) break;
                    if (connectTask.IsFaulted || connectTask.Result == null)
                    {
                        Exception e = connectTask.Exception?.GetBaseException();
                        ShowError($"Не удалось подключиться к {ip}: {e?.Message ?? "нет ответа"}");
                    }
                    else
                    {
                        connection = connectTask.Result;
                        state = State.WaitingStart;
                        message = "Подключено. Ждём начала боя…";
                    }
                    break;

                case State.WaitingStart:
                    if (!connection.IsConnected)
                    {
                        ShowError("Соединение с хостом потеряно: " + connection.Error);
                        break;
                    }
                    // Первое сообщение от хоста — "начинаем". Остальные (юниты, состояние) разберёт NetClientSync.
                    if (connection.TryReceive(out byte[] msg))
                    {
                        if ((MessageType)msg[0] != MessageType.Start)
                        {
                            ShowError("Хост прислал неожиданное сообщение. Версии игры отличаются?");
                            connection.Close();
                            break;
                        }
                        int version = new BinaryReader(new MemoryStream(msg, 1, msg.Length - 1)).ReadInt32();
                        if (version != NetProtocolInfo.Version)
                        {
                            ShowError($"Версии игры отличаются (у хоста {version}, у тебя {NetProtocolInfo.Version}). Обновите проект на обоих компьютерах.");
                            connection.Close();
                            break;
                        }
                        Begin(NetMode.Client, connection);
                    }
                    break;
            }
        }

        void Begin(NetMode mode, NetConnection conn)
        {
            bootstrap.StartBattle(mode, conn);
            Destroy(this);
        }

        void ShowError(string error)
        {
            listener?.Stop();
            listener = null;
            state = State.Error;
            message = error;
        }

        void OnDestroy()
        {
            // Меню закрыли, не дождавшись игрока (например, остановили Play).
            if (state == State.Hosting) listener?.Stop();
        }

        void OnGUI()
        {
            if (title == null || stylesVersion != UIScale.Version)
            {
                stylesVersion = UIScale.Version;
                title = new GUIStyle(GUI.skin.label) { fontSize = UIScale.Font(28), fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
                title.normal.textColor = Color.white;
                text = new GUIStyle(GUI.skin.label) { fontSize = UIScale.Font(17), wordWrap = true, alignment = TextAnchor.UpperCenter };
                text.normal.textColor = Color.white;
                button = new GUIStyle(GUI.skin.button) { fontSize = UIScale.Font(17) };
                field = new GUIStyle(GUI.skin.textField) { fontSize = UIScale.Font(17), alignment = TextAnchor.MiddleLeft };
            }

            // Размеры — в виртуальных единицах (см. UIScale), в пиксели их переводят R() и Px().
            const float w = 560, h = 560;
            var area = new Rect((UIScale.Width - w) / 2f, (UIScale.Height - h) / 2f, w, h);
            GUI.Box(UIScale.R(area), GUIContent.none);
            GUILayout.BeginArea(UIScale.R(area.x + 20, area.y + 16, w - 40, h - 32));
            GUILayout.Label("Линия огня", title, GUILayout.Height(UIScale.Px(40)));
            GUILayout.Space(UIScale.Px(8));

            switch (state)
            {
                case State.Menu:
                    DrawMainMenu();
                    break;
                case State.Hosting:
                    GUILayout.Label($"Ждём второго игрока на порту {NetSession.DefaultPort}.", text);
                    GUILayout.Label($"Адрес этого компьютера: {NetListener.LocalAddresses()}", text);
                    GUILayout.Label("Второй игрок вводит этот адрес в «Подключиться». Если Windows спросит про брандмауэр — разреши доступ в частной сети.", text);
                    GUILayout.Space(UIScale.Px(12));
                    if (GUILayout.Button("Отмена", button, GUILayout.Height(UIScale.Px(36))))
                    {
                        listener.Stop();
                        listener = null;
                        state = State.Menu;
                    }
                    break;
                case State.Connecting:
                case State.WaitingStart:
                    GUILayout.Label(state == State.Connecting ? $"Подключаемся к {ip}…" : message, text);
                    break;
                case State.Error:
                    GUILayout.Label(message, text);
                    GUILayout.Space(UIScale.Px(12));
                    if (GUILayout.Button("Назад", button, GUILayout.Height(UIScale.Px(36)))) state = State.Menu;
                    break;
            }
            GUILayout.EndArea();
        }

        void DrawMainMenu()
        {
            // Выбор фракции: у каждой своя игра (см. FactionRoster).
            Faction mine = TestBattleBootstrap.HostFaction;
            GUILayout.Label("Твоя фракция", text);
            GUILayout.BeginHorizontal();
            foreach (Faction f in new[] { Faction.Aegis, Faction.Monolith })
            {
                string label = (f == mine ? "● " : "") + "«" + FactionRoster.Name(f) + "»";
                if (GUILayout.Button(label, button, GUILayout.Height(UIScale.Px(34)))) TestBattleBootstrap.HostFaction = f;
            }
            GUILayout.EndHorizontal();
            GUILayout.Label(FactionRoster.Motto(mine), text);
            GUILayout.Space(UIScale.Px(10));

            GUILayout.Label("Бой против ИИ", text);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Лёгкий", button, GUILayout.Height(UIScale.Px(36)))) StartOffline(AiDifficulty.Easy);
            if (GUILayout.Button("Нормальный", button, GUILayout.Height(UIScale.Px(36)))) StartOffline(AiDifficulty.Normal);
            if (GUILayout.Button("Сложный", button, GUILayout.Height(UIScale.Px(36)))) StartOffline(AiDifficulty.Hard);
            GUILayout.EndHorizontal();

            GUILayout.Space(UIScale.Px(18));
            GUILayout.Label("Бой 1 на 1 по локальной сети", text);
            if (GUILayout.Button($"Создать игру (ты — «{FactionRoster.Name(mine)}», юг)", button, GUILayout.Height(UIScale.Px(36)))) StartHosting();

            GUILayout.Space(UIScale.Px(6));
            GUILayout.BeginHorizontal();
            GUILayout.Label("IP хоста:", text, GUILayout.Width(UIScale.Px(80)));
            ip = GUILayout.TextField(ip, field, GUILayout.Height(UIScale.Px(30)));
            GUILayout.EndHorizontal();
            if (GUILayout.Button("Подключиться (фракцию выбирает хост, ты — другая, север)", button, GUILayout.Height(UIScale.Px(36)))) StartConnecting();
        }

        void StartOffline(AiDifficulty level)
        {
            bootstrap.AiLevel = level;
            Begin(NetMode.Offline, null);
        }

        void StartHosting()
        {
            try
            {
                listener = new NetListener(NetSession.DefaultPort);
                state = State.Hosting;
            }
            catch (Exception e)
            {
                ShowError($"Не удалось открыть порт {NetSession.DefaultPort}: {e.Message}");
            }
        }

        void StartConnecting()
        {
            string host = ip.Trim();
            if (host.Length == 0) return;
            PlayerPrefs.SetString(IpPrefsKey, host);
            state = State.Connecting;
            connectTask = Task.Run(() => NetConnection.Connect(host, NetSession.DefaultPort));
        }
    }
}
