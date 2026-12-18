using LineOfFire.Containers;
using LineOfFire.Units;
using LineOfFire.Visibility;
using UnityEngine;

namespace LineOfFire.UI
{
    /// <summary>
    /// Подписи над зданиями и машинами: сколько бойцов внутри.
    /// Свои видны всегда, вражеский гарнизон — только если кто-то из него замечен.
    /// </summary>
    public class ContainerLabels : MonoBehaviour
    {
        [SerializeField] Camera cam;
        [SerializeField] int localPlayerId;

        GUIStyle ownStyle;
        GUIStyle enemyStyle;

        public void Init(Camera camera, int localPlayer)
        {
            cam = camera;
            localPlayerId = localPlayer;
        }

        void OnGUI()
        {
            if (cam == null) cam = Camera.main;
            if (cam == null || Event.current.type != EventType.Repaint) return;
            if (ownStyle == null)
            {
                ownStyle = new GUIStyle(GUI.skin.label) { fontSize = 13, fontStyle = FontStyle.Bold, alignment = TextAnchor.MiddleCenter };
                ownStyle.normal.textColor = new Color(0.55f, 0.8f, 1f);
                enemyStyle = new GUIStyle(ownStyle);
                enemyStyle.normal.textColor = new Color(1f, 0.45f, 0.4f);
            }

            foreach (UnitContainer c in UnitContainer.All)
            {
                if (c.Count == 0) continue;
                bool own = c.OwnerId == localPlayerId;
                if (!own && !AnyVisible(c)) continue;

                Collider col = c.BlockingCollider;
                Vector3 top = col != null ? new Vector3(col.bounds.center.x, col.bounds.max.y + 1.2f, col.bounds.center.z)
                                          : c.transform.position + Vector3.up * 3f;
                Vector3 sp = cam.WorldToScreenPoint(top);
                if (sp.z <= 0f) continue;

                string kind = c is VehicleTransport ? "Десант" : "Гарнизон";
                GUI.Label(new Rect(sp.x - 70f, Screen.height - sp.y - 10f, 140f, 20f),
                    $"{kind} {c.Count}/{c.Capacity}", own ? ownStyle : enemyStyle);
            }
        }

        bool AnyVisible(UnitContainer c)
        {
            foreach (Unit u in c.Occupants)
                if (VisibilitySystem.IsVisibleTo(localPlayerId, u)) return true;
            return false;
        }
    }
}
