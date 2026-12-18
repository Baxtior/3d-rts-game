using System.Collections.Generic;
using LineOfFire.Base;
using LineOfFire.Commands;
using LineOfFire.Containers;
using LineOfFire.Core;
using LineOfFire.UI;
using LineOfFire.Units;
using LineOfFire.Visibility;
using UnityEngine;

namespace LineOfFire.Selection
{
    /// <summary>
    /// Выделение и приказы мышью.
    /// ЛКМ — выбрать юнит, ЛКМ с протяжкой — рамка, Shift — добавить к выделению.
    /// ПКМ — приказ двигаться. Ctrl+1..9 — запомнить группу, 1..9 — выбрать группу.
    /// </summary>
    public class SelectionManager : MonoBehaviour
    {
        [SerializeField] Camera cam;
        [SerializeField] int localPlayerId;
        [SerializeField] float dragThreshold = 8f;
        [SerializeField] Color boxFill = new Color(0.3f, 0.8f, 0.4f, 0.15f);
        [SerializeField] Color boxBorder = new Color(0.3f, 0.9f, 0.4f, 0.9f);

        readonly List<Unit> selected = new List<Unit>();
        readonly Dictionary<int, List<int>> controlGroups = new Dictionary<int, List<int>>();

        Vector2 pressPosition;
        bool tracking;
        bool dragging;
        static Texture2D whiteTexture;

        public IReadOnlyList<Unit> Selected => selected;

        public void Init(Camera camera, int playerId)
        {
            cam = camera;
            localPlayerId = playerId;
        }

        void Awake()
        {
            if (whiteTexture == null)
            {
                whiteTexture = new Texture2D(1, 1);
                whiteTexture.SetPixel(0, 0, Color.white);
                whiteTexture.Apply();
            }
        }

        void Update()
        {
            if (cam == null) cam = Camera.main;
            if (cam == null) return;

            // Раненые и погибшие выпадают из выделения.
            for (int i = selected.Count - 1; i >= 0; i--)
            {
                Unit u = selected[i];
                if (u != null && u.isActiveAndEnabled && u.IsAlive) continue;
                if (u != null) u.SetSelected(false);
                selected.RemoveAt(i);
            }

            // Пока ставим постройку, мышью управляет BuildPlacement.
            if (BuildPlacement.ConsumedClick || global::LineOfFire.UI.GeneralPanel.ConsumedClick)
            {
                tracking = false;
                dragging = false;
            }
            else
            {
                HandleLeftMouse();
                HandleRightMouse();
            }
            HandleUnload();
            HandleControlGroups();
        }

        // ---------- Выделение ----------

        void HandleLeftMouse()
        {
            Vector2 mouse = GameInput.MousePosition;

            if (GameInput.LeftPressed)
            {
                // Клик по панели интерфейса не трогает выделение.
                if (UIBlocker.IsOverUI(mouse)) return;
                pressPosition = mouse;
                tracking = true;
                dragging = false;
            }

            if (tracking && GameInput.LeftHeld && (mouse - pressPosition).magnitude > dragThreshold)
                dragging = true;

            if (tracking && GameInput.LeftReleased)
            {
                if (dragging) BoxSelect(pressPosition, mouse, GameInput.ShiftHeld);
                else ClickSelect(mouse, GameInput.ShiftHeld);
                tracking = false;
                dragging = false;
            }
        }

        void ClickSelect(Vector2 screenPos, bool additive)
        {
            Unit hitUnit = UnitUnderCursor(screenPos);

            if (!additive) ClearSelection();

            if (hitUnit != null && hitUnit.IsAlive && hitUnit.OwnerId == localPlayerId)
            {
                if (additive && hitUnit.IsSelected) Deselect(hitUnit);
                else Select(hitUnit);
                return;
            }

            // Клик по своему гарнизону — выделяем бойцов внутри.
            // (Постройки базы выделяются как юниты — выше.)
            GarrisonBuilding building = BuildingUnderCursor(screenPos);
            if (building != null && building.OwnerId == localPlayerId)
                foreach (Unit u in building.Occupants)
                    if (u.IsAlive) Select(u);
        }

        void BoxSelect(Vector2 a, Vector2 b, bool additive)
        {
            if (!additive) ClearSelection();
            Rect rect = Rect.MinMaxRect(Mathf.Min(a.x, b.x), Mathf.Min(a.y, b.y),
                                        Mathf.Max(a.x, b.x), Mathf.Max(a.y, b.y));

            foreach (Unit u in Unit.All)
            {
                if (u.OwnerId != localPlayerId || !u.IsAlive || u.IsHiddenInside || u.IsStructure) continue;
                Vector3 sp = cam.WorldToScreenPoint(u.transform.position + Vector3.up * 0.9f);
                if (sp.z > 0f && rect.Contains(sp)) Select(u);
            }
        }

        void Select(Unit u)
        {
            if (u.IsSelected) return;
            u.SetSelected(true);
            selected.Add(u);
        }

        void Deselect(Unit u)
        {
            u.SetSelected(false);
            selected.Remove(u);
        }

        void ClearSelection()
        {
            foreach (var u in selected)
                if (u != null) u.SetSelected(false);
            selected.Clear();
        }

        // ---------- Приказы ----------

        void HandleRightMouse()
        {
            if (!GameInput.RightPressed || selected.Count == 0) return;
            Vector2 mouse = GameInput.MousePosition;
            if (UIBlocker.IsOverUI(mouse)) return;

            var ids = new int[selected.Count];
            for (int i = 0; i < selected.Count; i++) ids[i] = selected[i].Id;

            // Выделены только постройки — ПКМ ставит точку сбора.
            if (OnlyStructuresSelected())
            {
                if (!TryGetGroundPoint(mouse, out Vector3 rally)) return;
                CommandBus.Issue(new RallyCommand(localPlayerId, ids, rally));
                MoveMarker.Spawn(rally, new Color(1f, 0.85f, 0.3f));
                return;
            }

            // ПКМ инженерами по своему недорытому окопу — помочь рыть.
            if (HasEngineers() && TryGetFortificationUnderCursor(mouse, out var fort) &&
                fort.OwnerId == localPlayerId && !fort.IsComplete)
            {
                CommandBus.Issue(new FortifyCommand(localPlayerId, ids, fort.Definition.key, fort.Position, 0f, fort.Id));
                MoveMarker.Spawn(fort.Position, new Color(0.85f, 0.65f, 0.3f));
                return;
            }

            // ПКМ по своей машине с десантным отделением — пехота садится в неё.
            Unit clicked = UnitUnderCursor(mouse);
            if (clicked != null && clicked.OwnerId == localPlayerId && clicked.Transport != null && HasInfantry())
            {
                CommandBus.Issue(new EnterCommand(localPlayerId, ids, clicked.Transport.Id));
                MoveMarker.Spawn(clicked.transform.position, new Color(0.4f, 0.85f, 1f));
                return;
            }

            // ПКМ по зданию: пустое или своё — занять, с врагом внутри — атаковать гарнизон.
            GarrisonBuilding building = clicked == null ? BuildingUnderCursor(mouse) : null;
            if (building != null)
            {
                if (building.OwnerId >= 0 && building.OwnerId != localPlayerId)
                {
                    foreach (Unit occupant in building.Occupants)
                    {
                        if (!occupant.IsTargetable || !VisibilitySystem.IsVisibleTo(localPlayerId, occupant)) continue;
                        CommandBus.Issue(new AttackCommand(localPlayerId, ids, occupant.Id));
                        MoveMarker.Spawn(building.EntrancePoint(selected[0].transform.position), new Color(1f, 0.3f, 0.25f));
                        return;
                    }
                }
                else if (HasInfantry())
                {
                    CommandBus.Issue(new EnterCommand(localPlayerId, ids, building.Id));
                    MoveMarker.Spawn(building.EntrancePoint(selected[0].transform.position), new Color(0.4f, 0.85f, 1f));
                    return;
                }
            }

            // ПКМ по видимому врагу — атака.
            Unit enemy = clicked;
            if (enemy != null && enemy.IsAlive && enemy.OwnerId != localPlayerId && VisibilitySystem.IsVisibleTo(localPlayerId, enemy))
            {
                // Ctrl + ПКМ по вражескому бойцу: техника не стреляет издали, а давит его.
                bool ram = GameInput.CtrlHeld && enemy.IsInfantry;
                CommandBus.Issue(new AttackCommand(localPlayerId, ids, enemy.Id, ram));
                MoveMarker.Spawn(enemy.transform.position, ram ? new Color(1f, 0.55f, 0.1f) : new Color(1f, 0.3f, 0.25f));
                return;
            }

            if (!TryGetGroundPoint(mouse, out Vector3 point)) return;
            CommandBus.Issue(new MoveCommand(localPlayerId, ids, point));
            MoveMarker.Spawn(point, new Color(0.3f, 1f, 0.4f));
        }

        /// <summary>U — высадить десант из выделенных машин и вывести выделенных бойцов из зданий.</summary>
        void HandleUnload()
        {
            if (!GameInput.UnloadPressed || selected.Count == 0) return;
            var ids = new int[selected.Count];
            for (int i = 0; i < selected.Count; i++) ids[i] = selected[i].Id;
            CommandBus.Issue(new UnloadCommand(localPlayerId, ids));
        }

        bool HasEngineers()
        {
            foreach (Unit u in selected)
                if (u.Definition.isEngineer) return true;
            return false;
        }

        bool TryGetFortificationUnderCursor(Vector2 screenPos, out LineOfFire.Fortifications.Fortification fort)
        {
            fort = null;
            Ray ray = cam.ScreenPointToRay(screenPos);
            foreach (RaycastHit h in Physics.RaycastAll(ray, 2000f))
            {
                fort = h.collider.GetComponent<LineOfFire.Fortifications.Fortification>();
                if (fort != null) return true;
            }
            return false;
        }

        bool OnlyStructuresSelected()
        {
            foreach (Unit u in selected)
                if (!u.IsStructure) return false;
            return true;
        }

        bool HasInfantry()
        {
            foreach (Unit u in selected)
                if (u.IsInfantry) return true;
            return false;
        }

        GarrisonBuilding BuildingUnderCursor(Vector2 screenPos)
        {
            Ray ray = cam.ScreenPointToRay(screenPos);
            if (Physics.Raycast(ray, out RaycastHit hit, 2000f))
                return hit.collider.GetComponentInParent<GarrisonBuilding>();
            return null;
        }

        Unit UnitUnderCursor(Vector2 screenPos)
        {
            Ray ray = cam.ScreenPointToRay(screenPos);
            if (Physics.Raycast(ray, out RaycastHit hit, 2000f))
                return hit.collider.GetComponentInParent<Unit>();
            return null;
        }

        /// <summary>Точка на земле под курсором. Юниты лучом пропускаются.</summary>
        bool TryGetGroundPoint(Vector2 screenPos, out Vector3 point)
        {
            Ray ray = cam.ScreenPointToRay(screenPos);
            RaycastHit[] hits = Physics.RaycastAll(ray, 2000f);
            System.Array.Sort(hits, (x, y) => x.distance.CompareTo(y.distance));
            foreach (var h in hits)
            {
                if (h.collider.GetComponentInParent<Unit>() != null) continue;
                point = h.point;
                return true;
            }

            // Запасной вариант: плоскость y = 0.
            var ground = new Plane(Vector3.up, Vector3.zero);
            if (ground.Raycast(ray, out float enter))
            {
                point = ray.GetPoint(enter);
                return true;
            }
            point = default;
            return false;
        }

        // ---------- Группы ----------

        void HandleControlGroups()
        {
            for (int d = 1; d <= 9; d++)
            {
                if (!GameInput.DigitPressed(d)) continue;

                if (GameInput.CtrlHeld)
                {
                    var ids = new List<int>(selected.Count);
                    foreach (var u in selected) ids.Add(u.Id);
                    controlGroups[d] = ids;
                }
                else if (controlGroups.TryGetValue(d, out var ids))
                {
                    if (!GameInput.ShiftHeld) ClearSelection();
                    foreach (int id in ids)
                        if (Unit.TryGet(id, out Unit u) && u.IsAlive) Select(u);
                }
            }
        }

        // ---------- Рамка ----------

        void OnGUI()
        {
            if (!dragging) return;
            Vector2 a = pressPosition;
            Vector2 b = GameInput.MousePosition;
            // В OnGUI ось Y идёт сверху вниз.
            var rect = Rect.MinMaxRect(Mathf.Min(a.x, b.x), Screen.height - Mathf.Max(a.y, b.y),
                                       Mathf.Max(a.x, b.x), Screen.height - Mathf.Min(a.y, b.y));
            DrawRect(rect, boxFill);
            const float t = 1.5f;
            DrawRect(new Rect(rect.xMin, rect.yMin, rect.width, t), boxBorder);
            DrawRect(new Rect(rect.xMin, rect.yMax - t, rect.width, t), boxBorder);
            DrawRect(new Rect(rect.xMin, rect.yMin, t, rect.height), boxBorder);
            DrawRect(new Rect(rect.xMax - t, rect.yMin, t, rect.height), boxBorder);
        }

        static void DrawRect(Rect r, Color c)
        {
            Color old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, whiteTexture);
            GUI.color = old;
        }
    }
}
