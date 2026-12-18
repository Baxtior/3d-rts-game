using LineOfFire.Units;
using UnityEngine;

namespace LineOfFire.UI
{
    /// <summary>Простая панель боя: сколько юнитов осталось и итог боя. Временная, на OnGUI.</summary>
    public class BattleHud : MonoBehaviour
    {
        [SerializeField] int localPlayerId;

        GUIStyle style;
        GUIStyle bigStyle;
        string result;

        public void Init(int localPlayer) => localPlayerId = localPlayer;

        void Update()
        {
            if (result != null) return;
            int own = 0, enemy = 0;
            foreach (var u in Unit.All)
            {
                if (!u.IsAlive) continue;
                if (u.OwnerId == localPlayerId) own++;
                else enemy++;
            }
            if (enemy == 0) result = "Победа";
            else if (own == 0) result = "Поражение";
        }

        void OnGUI()
        {
            if (style == null)
            {
                style = new GUIStyle(GUI.skin.label) { fontSize = 16 };
                style.normal.textColor = Color.white;
                bigStyle = new GUIStyle(style) { fontSize = 48, alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            }

            int own = 0, enemySeen = 0, inCover = 0, pinned = 0, wounded = 0;
            foreach (var u in Unit.All)
            {
                if (u.OwnerId == localPlayerId)
                {
                    if (u.IsWounded) { wounded++; continue; }
                    if (!u.IsAlive) continue;
                    own++;
                    if (u.Brain != null && u.Brain.InCover) inCover++;
                    if (u.SuppressionState != SuppressionState.Normal) pinned++;
                }
                else if (u.IsAlive && u.RenderVisible) enemySeen++;
            }

            GUI.Label(new Rect(12, 8, 900, 24),
                $"Свои в строю: {own}   в укрытии: {inCover}   прижаты огнём: {pinned}   ранены: {wounded}   " +
                $"противник в поле зрения: {enemySeen}", style);
            GUI.Label(new Rect(12, 30, 900, 24),
                "ЛКМ — выбрать, рамка — выделить, ПКМ — идти / атаковать, Ctrl+1..9 — группа", style);

            if (result != null)
                GUI.Label(new Rect(0, Screen.height / 2f - 40, Screen.width, 80), result, bigStyle);
        }
    }
}
