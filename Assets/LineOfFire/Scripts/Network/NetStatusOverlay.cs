using LineOfFire.UI;
using UnityEngine;

namespace LineOfFire.Network
{
    /// <summary>Строка состояния сетевой игры и сообщение о потере связи. При выходе сообщает второму игроку.</summary>
    public class NetStatusOverlay : MonoBehaviour
    {
        GUIStyle style;
        GUIStyle big;
        int stylesVersion = -1;

        void OnGUI()
        {
            NetConnection conn = NetSession.Connection;
            if (conn == null) return;
            if (style == null || stylesVersion != UIScale.Version)
            {
                stylesVersion = UIScale.Version;
                style = new GUIStyle(GUI.skin.label) { fontSize = UIScale.Font(14), alignment = TextAnchor.UpperCenter };
                style.normal.textColor = new Color(0.8f, 0.95f, 1f);
                big = new GUIStyle(GUI.skin.label) { fontSize = UIScale.Font(30), fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
                big.normal.textColor = new Color(1f, 0.6f, 0.4f);
            }

            string role = (NetSession.IsHost ? "хост" : "клиент") + $" («{LineOfFire.Units.FactionRoster.Name(LineOfFire.Units.FactionRoster.Of(NetSession.LocalPlayerId))}»)";
            UIScale.Label(UIScale.R(new Rect(0, 74, UIScale.Width, 22)), $"Сетевая игра: ты — {role}, второй игрок {conn.RemoteAddress}", style);

            if (!conn.IsConnected)
                UIScale.Label(UIScale.R(new Rect(0, UIScale.Height / 2f + 70, UIScale.Width, 60)),
                    NetSession.IsHost ? "Второй игрок отключился" : "Связь с хостом потеряна", big);
        }

        void OnApplicationQuit() => Leave();

        void OnDestroy() => Leave();

        static void Leave()
        {
            NetConnection conn = NetSession.Connection;
            if (conn == null) return;
            if (conn.IsConnected) conn.Send(MessageType.Bye, (byte[])null);
            NetSession.Shutdown();
        }
    }
}
