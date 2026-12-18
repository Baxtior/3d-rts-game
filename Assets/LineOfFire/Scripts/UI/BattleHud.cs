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
        int stylesVersion = -1;

        void Update()
        {
            smoothedDelta = Mathf.Lerp(smoothedDelta, Time.unscaledDeltaTime, 0.05f);
            UIScale.HandleInput();
            if (result != null || !BattleRules.IsOver) return;
            result = (BattleRules.WinnerId == localPlayerId ? "Победа" : "Поражение") + "\n" + BattleRules.Reason;
            // Вскрываем карты: какую стратегию держал ИИ.
            if (commander != null)
            {
                var st = commander.CurrentStrategy;
                string name = st == LineOfFire.AI.EnemyCommander.Strategy.Rush ? "ранний раш"
                            : st == LineOfFire.AI.EnemyCommander.Strategy.Tech ? "упор в технику" : "глухая оборона";
                result += $"\nИИ под конец играл: {name}";
            }
        }

        void OnGUI()
        {
            if (style == null || stylesVersion != UIScale.Version)
            {
                stylesVersion = UIScale.Version;
                style = new GUIStyle(GUI.skin.label) { fontSize = UIScale.Font(16) };
                style.normal.textColor = Color.white;
                bigStyle = new GUIStyle(style) { fontSize = UIScale.Font(48), alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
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

            // Тёмная подложка под строками состояния — чтобы текст читался на любом фоне.
            GUI.Box(UIScale.R(6, 4, 940, commander != null ? 76 : 54), GUIContent.none);
            UIScale.Label(UIScale.R(new Rect(12, 6, 930, 24)),
                $"Свои в строю: {own}   в укрытии: {inCover}   прижаты огнём: {pinned}   ранены: {wounded}   " +
                $"противник в поле зрения: {enemySeen}", style);
            UIScale.Label(UIScale.R(new Rect(12, 28, 930, 24)),
                "ЛКМ — выбрать, рамка — выделить, ПКМ — идти / атаковать, Ctrl+1..9 — группа, U — высадить, Ctrl +/− — размер текста", style);

            // Для плейтеста: цель прототипа — 100 бойцов при 60 кадрах в секунду.
            int soldiers = 0;
            foreach (var u in Unit.All)
                if (!u.IsDead && !u.IsStructure) soldiers++;
            UIScale.Label(UIScale.R(new Rect(UIScale.Width - 330, 104, 320, 22)),
                $"FPS: {Mathf.RoundToInt(1f / Mathf.Max(0.0001f, smoothedDelta))}   юнитов на карте: {soldiers}", style);

            if (commander != null)
                UIScale.Label(UIScale.R(new Rect(12, 50, 930, 24)),
                    commander.Difficulty == LineOfFire.AI.AiDifficulty.Easy
                        ? $"ИИ противника ({DifficultyName(commander.Difficulty)}): {commander.Status}"
                        : $"ИИ противника ({DifficultyName(commander.Difficulty)}): планы скрыты — разведывай", style);

            if (result != null)
                UIScale.Label(UIScale.R(new Rect(0, UIScale.Height / 2f - 70, UIScale.Width, 140)), result, bigStyle);
        }

        static string DifficultyName(AiDifficulty d) =>
            d == AiDifficulty.Easy ? "лёгкий" : d == AiDifficulty.Hard ? "сложный" : "нормальный";
    }
}
