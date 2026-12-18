using LineOfFire.Units;
using LineOfFire.Visibility;
using UnityEngine;

namespace LineOfFire.UI
{
    /// <summary>
    /// Полоски над юнитами (только у видимых):
    /// - здоровье — у выделенных и раненых;
    /// - подавление (жёлтая → оранжевая) — когда боец под огнём;
    /// - голубой квадрат слева — боец в укрытии;
    /// - у раненого — "+" и красная полоска времени до гибели;
    /// - у медика за работой — белая полоска прогресса.
    /// Сделано на OnGUI для простоты прототипа; позже заменим на UI Toolkit.
    /// </summary>
    public class HealthBars : MonoBehaviour
    {
        [SerializeField] Camera cam;
        [SerializeField] int localPlayerId;

        static Texture2D white;
        GUIStyle woundStyle;

        public void Init(Camera camera, int localPlayer)
        {
            cam = camera;
            localPlayerId = localPlayer;
        }

        void Awake()
        {
            if (white != null) return;
            white = new Texture2D(1, 1);
            white.SetPixel(0, 0, Color.white);
            white.Apply();
        }

        void OnGUI()
        {
            if (cam == null) cam = Camera.main;
            if (cam == null || Event.current.type != EventType.Repaint) return;
            if (woundStyle == null || stylesVersion != UIScale.Version)
            {
                stylesVersion = UIScale.Version;
                moduleStyle = null;
                woundStyle = new GUIStyle(GUI.skin.label)
                {
                    fontSize = UIScale.Font(18), fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter
                };
                woundStyle.normal.textColor = new Color(1f, 0.3f, 0.25f);
            }

            foreach (Unit u in Unit.All)
            {
                if (u.IsDead || !u.RenderVisible || u.IsHiddenInside) continue;
                // «Призрак» разведанной постройки в тумане: её нынешнее состояние неизвестно.
                if (u.OwnerId != localPlayerId && !VisibilitySystem.IsVisibleTo(localPlayerId, u)) continue;
                bool own = u.OwnerId == localPlayerId;

                float headHeight = u.IsWounded ? 0.8f
                    : u.IsStructure ? u.Definition.footprint.y + 1.5f
                    : u.Definition.height + 0.6f;
                // Всё ниже — в виртуальных единицах экрана (см. UIScale), в пиксели переводит R().
                Vector3 sp = UIScale.FromScreen(cam.WorldToScreenPoint(u.transform.position + Vector3.up * headHeight));
                if (sp.z <= 0f) continue;

                float width = u.IsStructure ? 80f : u.Definition.isVehicle ? 50f : 28f;
                float x = sp.x - width / 2f;
                float y = UIScale.Height - sp.y;

                if (u.IsWounded)
                {
                    UIScale.Label(UIScale.R(sp.x - 10f, y - 22f, 20f, 22f), "+", woundStyle);
                    DrawBar(UIScale.R(x, y, width, 3f), u.BleedOutFraction, new Color(0.9f, 0.15f, 0.15f));
                    continue;
                }

                // Состояние модулей техники
                string moduleStatus = u.Modules != null ? u.Modules.StatusText() : null;
                if (moduleStatus != null)
                    UIScale.Label(UIScale.R(sp.x - 90f, y - 24f, 180f, 20f), moduleStatus, ModuleStyle());

                bool damaged = u.Health < u.MaxHealth;
                bool suppressed = u.Suppression > 5f;
                bool treating = u.Brain != null && u.Brain.CurrentActivity == UnitBrain.Activity.Treating;

                // Дрон: свой заряд батареи виден всегда, заглушённый РЭБ дрон помечен.
                if (u.IsDrone)
                {
                    if (own && u.Definition.batterySeconds > 0f)
                        DrawBar(UIScale.R(x, y - 6f, width, 3f), u.BatteryFraction,
                                u.BatteryFraction < 0.25f ? new Color(1f, 0.35f, 0.2f) : new Color(0.3f, 0.8f, 1f));
                    if (u.IsJammed)
                        UIScale.Label(UIScale.R(sp.x - 40f, y - 26f, 80f, 20f), "РЭБ", woundStyle);
                }

                if (!u.IsSelected && !damaged && !suppressed && !treating) continue;

                // Здоровье
                float frac = u.Health / u.MaxHealth;
                Color fill = own
                    ? Color.Lerp(new Color(0.9f, 0.2f, 0.15f), new Color(0.3f, 0.9f, 0.35f), frac)
                    : new Color(0.9f, 0.25f, 0.2f);
                DrawBar(UIScale.R(x, y, width, 4f), frac, fill);

                // Подавление
                if (suppressed)
                {
                    float s = u.Suppression / 100f;
                    Color sc = u.SuppressionState == SuppressionState.Normal
                        ? new Color(1f, 0.9f, 0.3f)
                        : u.SuppressionState == SuppressionState.Pinned ? new Color(1f, 0.6f, 0.15f) : new Color(1f, 0.3f, 0.1f);
                    DrawBar(UIScale.R(x, y + 6f, width, 3f), s, sc);
                }

                // Укрытие
                if (own && u.Brain != null && u.Brain.InCover)
                    Draw(UIScale.R(x - 8f, y - 1f, 6f, 6f), new Color(0.4f, 0.85f, 1f));

                // Медик работает
                if (treating)
                    DrawBar(UIScale.R(x, y - 6f, width, 3f), u.Brain.TreatProgress, Color.white);
            }
        }

        GUIStyle moduleStyle;
        int stylesVersion = -1;

        GUIStyle ModuleStyle()
        {
            if (moduleStyle == null)
            {
                moduleStyle = new GUIStyle(GUI.skin.label) { fontSize = UIScale.Font(14), alignment = TextAnchor.MiddleCenter };
                moduleStyle.normal.textColor = new Color(1f, 0.75f, 0.3f);
            }
            return moduleStyle;
        }

        static void DrawBar(Rect r, float fraction, Color color)
        {
            Draw(new Rect(r.x - 1, r.y - 1, r.width + 2, r.height + 2), new Color(0f, 0f, 0f, 0.7f));
            Draw(new Rect(r.x, r.y, r.width * Mathf.Clamp01(fraction), r.height), color);
        }

        static void Draw(Rect r, Color c)
        {
            Color old = GUI.color;
            GUI.color = c;
            GUI.DrawTexture(r, white);
            GUI.color = old;
        }
    }
}
