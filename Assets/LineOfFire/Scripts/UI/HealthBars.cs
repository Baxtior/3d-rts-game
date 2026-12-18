using LineOfFire.Units;
using UnityEngine;

namespace LineOfFire.UI
{
    /// <summary>
    /// Полоски здоровья над юнитами: у выделенных и у раненых, если юнит виден.
    /// Сделано на OnGUI для простоты прототипа; позже заменим на UI Toolkit.
    /// </summary>
    public class HealthBars : MonoBehaviour
    {
        [SerializeField] Camera cam;
        [SerializeField] int localPlayerId;

        static Texture2D white;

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

            foreach (Unit u in Unit.All)
            {
                if (!u.IsAlive || !u.RenderVisible) continue;
                bool damaged = u.Health < u.MaxHealth;
                if (!u.IsSelected && !damaged) continue;

                Vector3 head = u.transform.position + Vector3.up * (u.Definition.height + 0.6f);
                Vector3 sp = cam.WorldToScreenPoint(head);
                if (sp.z <= 0f) continue;

                float width = u.Definition.isVehicle ? 50f : 28f;
                const float h = 4f;
                var rect = new Rect(sp.x - width / 2f, Screen.height - sp.y, width, h);
                float frac = u.Health / u.MaxHealth;

                Draw(new Rect(rect.x - 1, rect.y - 1, rect.width + 2, rect.height + 2), new Color(0f, 0f, 0f, 0.7f));
                Color fill = u.OwnerId == localPlayerId
                    ? Color.Lerp(new Color(0.9f, 0.2f, 0.15f), new Color(0.3f, 0.9f, 0.35f), frac)
                    : new Color(0.9f, 0.25f, 0.2f);
                Draw(new Rect(rect.x, rect.y, rect.width * frac, rect.height), fill);
            }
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
