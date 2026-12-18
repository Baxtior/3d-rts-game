using System.Collections.Generic;
using LineOfFire.Base;
using LineOfFire.Commands;
using LineOfFire.Core;
using LineOfFire.Economy;
using LineOfFire.Fortifications;
using LineOfFire.Selection;
using LineOfFire.Units;
using UnityEngine;

namespace LineOfFire.UI
{
    /// <summary>
    /// Панель базы (временная, на OnGUI):
    /// справа вверху — ресурсы и точки; внизу — выбранная постройка: найм, очередь, стройка.
    /// Также подписи над точками снабжения на карте.
    /// </summary>
    public class BasePanel : MonoBehaviour
    {
        [SerializeField] int localPlayerId;
        [SerializeField] SelectionManager selection;
        [SerializeField] Camera cam;

        GUIStyle label;
        GUIStyle small;
        GUIStyle button;
        GUIStyle pointLabel;
        GUIStyle box;
        int stylesVersion = -1;

        public void Init(SelectionManager selectionManager, Camera camera, int playerId)
        {
            selection = selectionManager;
            cam = camera;
            localPlayerId = playerId;
        }

        void EnsureStyles()
        {
            if (label != null && stylesVersion == UIScale.Version) return;
            stylesVersion = UIScale.Version;
            label = new GUIStyle(GUI.skin.label) { fontSize = UIScale.Font(16) };
            label.normal.textColor = Color.white;
            small = new GUIStyle(label) { fontSize = UIScale.Font(13), wordWrap = true };
            button = new GUIStyle(GUI.skin.button) { fontSize = UIScale.Font(14), wordWrap = true };
            pointLabel = new GUIStyle(label) { fontSize = UIScale.Font(15), alignment = TextAnchor.MiddleCenter, fontStyle = FontStyle.Bold };
            box = new GUIStyle(GUI.skin.box);
        }

        void OnGUI()
        {
            EnsureStyles();
            if (cam == null) cam = Camera.main;
            DrawCapturePoints();
            DrawResources();
            DrawSelectionPanel();
        }

        // ---------- Ресурсы ----------

        void DrawResources()
        {
            PlayerEconomy.Stock s = PlayerEconomy.Get(localPlayerId);
            var r = new Rect(UIScale.Width - 330, 8, 320, 92);
            UIBlocker.Register(UIScale.R(r));
            GUI.Box(UIScale.R(r), GUIContent.none, box);
            UIScale.Label(UIScale.R(new Rect(r.x + 10, r.y + 6, 300, 22)),
                $"Снабжение: {Mathf.FloorToInt(s.Supply)}  (+{s.SupplyIncome:0.0}/с)", label);
            UIScale.Label(UIScale.R(new Rect(r.x + 10, r.y + 28, 300, 22)), $"Топливо: {Mathf.FloorToInt(s.Fuel)}", label);

            int own = CapturePoint.CountOwnedBy(localPlayerId);
            string dom = "";
            float mine = BattleRules.DominationSeconds(localPlayerId);
            if (mine > 0f) dom = $"  удержание {Format(BattleRules.DominationTime - mine)}";
            else
            {
                foreach (int p in PlayerEconomy.Players)
                {
                    if (p == localPlayerId) continue;
                    float t = BattleRules.DominationSeconds(p);
                    if (t > 0f) dom = $"  враг удерживает: {Format(BattleRules.DominationTime - t)}";
                }
            }
            UIScale.Label(UIScale.R(new Rect(r.x + 10, r.y + 50, 300, 22)),
                $"Точки: {own}/{CapturePoint.All.Count}{dom}", label);
            if (BuildPlacement.IsActive)
                UIScale.Label(UIScale.R(new Rect(r.x + 10, r.y + 70, 310, 22)),
                    $"Стройка: {BuildPlacement.PendingName} (R — поворот, Esc — отмена)", small);
        }

        static string Format(float seconds)
        {
            int s = Mathf.Max(0, Mathf.CeilToInt(seconds));
            return $"{s / 60}:{s % 60:00}";
        }

        // ---------- Выбранная постройка ----------

        void DrawSelectionPanel()
        {
            if (selection == null) return;
            IReadOnlyList<Unit> sel = selection.Selected;
            if (sel.Count == 0) return;

            Unit structure = null;
            SupplyTruck truck = null;
            var engineers = new List<Unit>();
            foreach (Unit u in sel)
            {
                if (u == null || !u.IsAlive) continue;
                if (u.IsStructure && structure == null) structure = u;
                if (truck == null) truck = u.GetComponent<SupplyTruck>();
                if (u.Definition.isEngineer) engineers.Add(u);
            }

            if (structure != null) DrawStructure(structure);
            else if (engineers.Count > 0) DrawEngineers(engineers);
            else if (truck != null) DrawTruck(truck);
        }

        void DrawEngineers(List<Unit> engineers)
        {
            var r = new Rect(12, UIScale.Height - 118, 520, 106);
            UIBlocker.Register(UIScale.R(r));
            GUI.Box(UIScale.R(r), GUIContent.none, box);

            // Что сейчас роют выделенные инженеры.
            Fortification digging = null;
            foreach (Unit u in engineers)
                if (u.Brain != null && u.Brain.DigTarget != null) digging = u.Brain.DigTarget;
            // У клиента сетевой игры мозг юнитов не работает — ищем недорытый окоп рядом с инженером.
            if (digging == null)
                foreach (Fortification f in Fortification.All)
                {
                    if (f.IsComplete || f.OwnerId != localPlayerId) continue;
                    foreach (Unit u in engineers)
                        if ((u.transform.position - f.WorkPoint(u.transform.position)).sqrMagnitude < 4f) digging = f;
                }
            string state = digging != null ? $"роют окоп: {Mathf.FloorToInt(digging.Progress * 100f)}%" : "свободны";
            UIScale.Label(UIScale.R(new Rect(r.x + 10, r.y + 6, 500, 22)), $"Инженеры: {engineers.Count}, {state}", label);

            FortificationDefinition trench = FortificationCatalog.Trench;
            GUI.enabled = PlayerEconomy.Get(localPlayerId).Supply >= trench.costSupply;
            if (GUI.Button(UIScale.R(new Rect(r.x + 10, r.y + 32, 150, 44)), $"{trench.displayName}\n{trench.costSupply} сн.", button))
            {
                var ids = new int[engineers.Count];
                for (int i = 0; i < ids.Length; i++) ids[i] = engineers[i].Id;
                BuildPlacement.BeginFortification(trench.key, ids);
            }
            GUI.enabled = true;
            UIScale.Label(UIScale.R(new Rect(r.x + 170, r.y + 32, 340, 70)),
                "Окоп на 5–6 бойцов: защита со всех сторон. Чем больше инженеров, тем быстрее. " +
                "R — повернуть, ПКМ по недорытому окопу — помочь.", small);
        }

        void DrawTruck(SupplyTruck truck)
        {
            var r = new Rect(12, UIScale.Height - 80, 420, 68);
            UIBlocker.Register(UIScale.R(r));
            GUI.Box(UIScale.R(r), GUIContent.none, box);
            UIScale.Label(UIScale.R(new Rect(r.x + 10, r.y + 6, 400, 22)), "Грузовик снабжения", label);
            UIScale.Label(UIScale.R(new Rect(r.x + 10, r.y + 28, 400, 36)),
                truck.StatusText() + ". Сам возит топливо со склада в штаб. ПКМ — отправить в точку.", small);
        }

        void DrawStructure(Unit s)
        {
            UnitDefinition def = s.Definition;
            int buttons = (def.produces?.Length ?? 0) + (def.builds?.Length ?? 0);
            var r = new Rect(12, UIScale.Height - 192, Mathf.Max(620f, 20f + buttons * 122f), 180);
            UIBlocker.Register(UIScale.R(r));
            GUI.Box(UIScale.R(r), GUIContent.none, box);

            UIScale.Label(UIScale.R(new Rect(r.x + 10, r.y + 6, 400, 22)),
                $"{def.displayName}   {Mathf.CeilToInt(s.Health)}/{Mathf.CeilToInt(def.maxHealth)}", label);

            if (!s.IsConstructed)
            {
                UIScale.Label(UIScale.R(new Rect(r.x + 10, r.y + 32, 600, 22)),
                    $"Строится: {Mathf.FloorToInt(s.ConstructionProgress * 100f)}%", label);
                return;
            }

            float x = r.x + 10;
            float y = r.y + 34;
            const float bw = 116, bh = 56;

            // Найм.
            ProductionQueue queue = s.GetComponent<ProductionQueue>();
            string hint = null;
            if (queue != null && def.produces != null)
            {
                foreach (string key in def.produces)
                {
                    UnitDefinition ud = UnitCatalog.ForPlayer(localPlayerId, key);
                    if (ud == null) continue;
                    // Если нанять нельзя, на кнопке сразу видно почему.
                    string blocked = WhyCannotHire(ud, queue);
                    GUI.enabled = blocked == null;
                    string text = blocked == null ? $"{ud.displayName}\n{Cost(ud)}" : $"{ud.displayName}\n{blocked}";
                    if (GUI.Button(UIScale.R(new Rect(x, y, bw, bh)), text, button))
                        CommandBus.Issue(new ProduceCommand(localPlayerId, s.Id, key));
                    x += bw + 6;
                    if (blocked != null && ud.costFuel > 0 && PlayerEconomy.Get(localPlayerId).Fuel < ud.costFuel)
                        hint = "Технике нужно топливо: его возят грузовики со склада в штаб. Найми грузовик в штабе (2–3 грузовика — хороший запас).";
                }
                GUI.enabled = true;
            }

            // Постройки (у штаба).
            if (def.builds != null)
            {
                foreach (string key in def.builds)
                {
                    UnitDefinition bd = UnitCatalog.ForPlayer(localPlayerId, key);
                    if (bd == null) continue;
                    GUI.enabled = PlayerEconomy.CanAfford(localPlayerId, bd);
                    if (GUI.Button(UIScale.R(new Rect(x, y, bw, bh)), $"Построить: {bd.displayName}\n{Cost(bd)}", button))
                        BuildPlacement.Begin(key);
                    x += bw + 6;
                }
                GUI.enabled = true;
            }

            // Очередь: клик по элементу — отменить (деньги вернутся).
            if (queue != null)
            {
                float qy = y + bh + 10;
                UIScale.Label(UIScale.R(new Rect(r.x + 10, qy, 80, 22)), "Очередь:", small);
                float qx = r.x + 80;
                for (int i = 0; i < queue.Queue.Count; i++)
                {
                    UnitDefinition qd = UnitCatalog.ForPlayer(localPlayerId, queue.Queue[i]);
                    string text = qd != null ? qd.displayName : queue.Queue[i];
                    if (i == 0) text += $" {Mathf.FloorToInt(queue.Progress * 100f)}%";
                    if (GUI.Button(UIScale.R(new Rect(qx, qy, 96, 24)), text, button))
                    {
                        CommandBus.Issue(new CancelProductionCommand(localPlayerId, s.Id, i));
                        break;
                    }
                    qx += 100;
                }
                UIScale.Label(UIScale.R(new Rect(r.x + 10, qy + 30, 600, 36)),
                    hint ?? "Клик по юниту в очереди — отменить. ПКМ по земле — точка сбора для новых юнитов.", small);
            }
        }

        /// <summary>Почему сейчас нельзя нанять юнита (null — можно).</summary>
        string WhyCannotHire(UnitDefinition d, ProductionQueue queue)
        {
            if (queue.Queue.Count >= ProductionQueue.MaxQueue) return "очередь полна";
            PlayerEconomy.Stock st = PlayerEconomy.Get(localPlayerId);
            int needSupply = Mathf.CeilToInt(d.costSupply - st.Supply);
            int needFuel = Mathf.CeilToInt(d.costFuel - st.Fuel);
            if (needFuel > 0 && needSupply > 0) return $"не хватает {needSupply} сн. и {needFuel} топл.";
            if (needFuel > 0) return $"не хватает {needFuel} топл.";
            if (needSupply > 0) return $"не хватает {needSupply} сн.";
            return null;
        }

        static string Cost(UnitDefinition d) =>
            d.costFuel > 0 ? $"{d.costSupply} сн. + {d.costFuel} топл." : $"{d.costSupply} сн.";

        // ---------- Точки на карте ----------

        void DrawCapturePoints()
        {
            if (cam == null) return;
            foreach (CapturePoint p in CapturePoint.All)
            {
                Vector3 sp = UIScale.FromScreen(cam.WorldToScreenPoint(p.transform.position + Vector3.up * 7f));
                if (sp.z <= 0f) continue;
                string owner = p.OwnerId < 0 ? "ничья" : p.OwnerId == localPlayerId ? "наша" : "враг";
                string text = $"{p.DisplayName} ({owner})";
                if (p.IsContested) text += " — бой";
                else if (p.Progress > 0f && p.Progress < 100f) text += $" {Mathf.FloorToInt(p.Progress)}%";
                Color c = p.OwnerId < 0 ? Color.white : PlayerColors.For(p.OwnerId);
                Color old = pointLabel.normal.textColor;
                pointLabel.normal.textColor = c;
                UIScale.Label(UIScale.R(new Rect(sp.x - 110, UIScale.Height - sp.y - 12, 220, 24)), text, pointLabel);
                pointLabel.normal.textColor = old;
            }
        }
    }
}
