using LineOfFire.AI;
using LineOfFire.Base;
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

        EnemyCommander commander;

        public void Init(int localPlayer, EnemyCommander enemyAi = null)
        {
            localPlayerId = localPlayer;
            commander = enemyAi;
        }

        float smoothedDelta = 1f / 60f;

        void Update()
        {
            smoothedDelta = Mathf.Lerp(smoothedDelta, Time.unscaledDeltaTime, 0.05f);
            if (result != null || !BattleRules.IsOver) return;
            result = (BattleRules.WinnerId == localPlayerId ? "Победа" : "Поражение") + "\n" + BattleRules.Reason;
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
                if (u.IsStructure) continue;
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
                "ЛКМ — выбрать, рамка — выделить, ПКМ — идти / атаковать, Ctrl+1..9 — группа, U — высадить", style);

            // Для плейтеста: цель прототипа — 100 бойцов при 60 кадрах в секунду.
            int soldiers = 0;
            foreach (var u in Unit.All)
                if (!u.IsDead && !u.IsStructure) soldiers++;
            GUI.Label(new Rect(Screen.width - 330, 104, 320, 22),
                $"FPS: {Mathf.RoundToInt(1f / Mathf.Max(0.0001f, smoothedDelta))}   юнитов на карте: {soldiers}", style);

            if (commander != null)
                GUI.Label(new Rect(12, 52, 900, 24),
                    $"ИИ противника ({DifficultyName(commander.Difficulty)}): {commander.Status}", style);

            if (result != null)
                GUI.Label(new Rect(0, Screen.height / 2f - 70, Screen.width, 140), result, bigStyle);
        }

        static string DifficultyName(AiDifficulty d) =>
            d == AiDifficulty.Easy ? "лёгкий" : d == AiDifficulty.Hard ? "сложный" : "нормальный";
    }
}
