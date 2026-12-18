using LineOfFire.Abilities;
using LineOfFire.Base;
using LineOfFire.Commands;
using LineOfFire.Core;
using UnityEngine;

namespace LineOfFire.UI
{
    /// <summary>
    /// Панель генерала справа: очки командования и способности (кнопки или F1–F3).
    /// После выбора способности — прицеливание: круг за курсором, ЛКМ — применить, ПКМ или Esc — отмена.
    /// </summary>
    public class GeneralPanel : MonoBehaviour
    {
        static GeneralPanel instance;

        [SerializeField] Camera cam;
        [SerializeField] int localPlayerId;

        AbilityDefinition pending;
        GameObject marker;
        Renderer markerRenderer;
        int endedFrame = -10;

        GUIStyle label;
        GUIStyle small;
        GUIStyle button;
        GUIStyle box;
        int stylesVersion = -1;

        /// <summary>Идёт прицеливание (или закончилось только что) — клик мышью не должен выделять юнитов.</summary>
        public static bool ConsumedClick =>
            instance != null && (instance.pending != null || Time.frameCount - instance.endedFrame <= 1);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => instance = null;

        public void Init(Camera camera, int playerId)
        {
            cam = camera;
            localPlayerId = playerId;
        }

        void Awake() => instance = this;

        void OnDestroy()
        {
            if (instance == this) instance = null;
        }

        void Begin(AbilityDefinition def)
        {
            if (!GeneralAbilities.CanUse(localPlayerId, def.type)) return;
            BuildPlacement.CancelActive();
            pending = def;
            if (marker == null)
            {
                marker = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                marker.name = "AbilityTarget";
                Destroy(marker.GetComponent<Collider>());
                markerRenderer = marker.GetComponent<Renderer>();
                markerRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            marker.transform.localScale = new Vector3(def.radius * 2f, 0.02f, def.radius * 2f);
            marker.SetActive(true);
        }

        void Stop()
        {
            if (pending != null) endedFrame = Time.frameCount;
            pending = null;
            if (marker != null) marker.SetActive(false);
        }

        /// <summary>Способности фракции этого игрока: у «Эгиды» и «Монолита» они разные.</summary>
        AbilityDefinition[] Mine => AbilityCatalog.ForFaction(LineOfFire.Units.FactionRoster.Of(localPlayerId));

        void Update()
        {
            var mine = Mine;
            for (int i = 0; i < mine.Length; i++)
                if (GameInput.AbilityPressed(i)) Begin(mine[i]);

            if (pending == null) return;
            if (cam == null) cam = Camera.main;
            if (cam == null) return;

            if (GameInput.CancelPressed || GameInput.RightPressed || !GeneralAbilities.CanUse(localPlayerId, pending.type))
            {
                Stop();
                return;
            }

            Vector2 mouse = GameInput.MousePosition;
            var ground = new Plane(Vector3.up, Vector3.zero);
            Ray ray = cam.ScreenPointToRay(mouse);
            if (!ground.Raycast(ray, out float enter)) return;
            Vector3 point = ray.GetPoint(enter);
            marker.transform.position = point + Vector3.up * 0.12f;
            bool strike = pending.type == AbilityType.Artillery || pending.type == AbilityType.Barrage || pending.type == AbilityType.Precision;
            Color color = strike ? new Color(1f, 0.3f, 0.2f, 0.3f)
                        : pending.type == AbilityType.Smoke ? new Color(0.8f, 0.8f, 0.8f, 0.3f)
                        : new Color(0.3f, 0.8f, 1f, 0.25f);
            markerRenderer.sharedMaterial = Materials.GetTransparent(color);

            if (GameInput.LeftPressed && !UIBlocker.IsOverUI(mouse))
            {
                CommandBus.Issue(new AbilityCommand(localPlayerId, pending.type, point));
                Stop();
            }
        }

        void EnsureStyles()
        {
            if (label != null && stylesVersion == UIScale.Version) return;
            stylesVersion = UIScale.Version;
            label = new GUIStyle(GUI.skin.label) { fontSize = UIScale.Font(16), fontStyle = FontStyle.Bold };
            label.normal.textColor = Color.white;
            small = new GUIStyle(GUI.skin.label) { fontSize = UIScale.Font(13), wordWrap = true };
            small.normal.textColor = new Color(0.85f, 0.85f, 0.85f);
            button = new GUIStyle(GUI.skin.button) { fontSize = UIScale.Font(13), wordWrap = true, alignment = TextAnchor.MiddleLeft };
            box = new GUIStyle(GUI.skin.box);
        }

        void OnGUI()
        {
            EnsureStyles();
            var abilities = Mine;
            const float rowHeight = 58f;
            var r = new Rect(UIScale.Width - 390, 132, 380, 36 + abilities.Length * rowHeight + (pending != null ? 24 : 0));
            UIBlocker.Register(UIScale.R(r));
            GUI.Box(UIScale.R(r), GUIContent.none, box);

            float pts = GeneralAbilities.Points(localPlayerId);
            UIScale.Label(UIScale.R(new Rect(r.x + 10, r.y + 6, 300, 24)),
                $"Генерал: {Mathf.FloorToInt(pts)} оч. командования", label);

            for (int i = 0; i < abilities.Length; i++)
            {
                AbilityDefinition def = abilities[i];
                float cd = GeneralAbilities.CooldownLeft(localPlayerId, def.type);
                bool usable = GeneralAbilities.CanUse(localPlayerId, def.type);
                string state = cd > 0f ? $"через {Mathf.CeilToInt(cd)} с"
                             : pts < def.cost ? $"нужно {def.cost} оч."
                             : $"{def.cost} оч.";
                var b = new Rect(r.x + 10, r.y + 34 + i * rowHeight, 360, rowHeight - 6);
                bool wasEnabled = GUI.enabled;
                GUI.enabled = usable;
                string text = $"F{i + 1}  {def.displayName} — {state}\n{def.description}";
                if (GUI.Button(UIScale.R(b), text, button)) Begin(def);
                GUI.enabled = wasEnabled;
            }

            if (pending != null)
                UIScale.Label(UIScale.R(new Rect(r.x + 10, r.y + 34 + abilities.Length * rowHeight, 300, 22)),
                              "ЛКМ — применить, ПКМ или Esc — отмена", small);
        }
    }
}
