using System.Collections.Generic;
using LineOfFire.CameraControl;
using LineOfFire.Commands;
using LineOfFire.Core;
using LineOfFire.Economy;
using LineOfFire.Selection;
using LineOfFire.Units;
using LineOfFire.Visibility;
using UnityEngine;

namespace LineOfFire.UI
{
    /// <summary>
    /// Мини-карта справа внизу: местность, точки, свои войска и замеченные враги, рамка камеры.
    /// ЛКМ (можно тянуть) — перевести камеру, ПКМ — отправить выделенных туда.
    /// Своя база всегда внизу: у второго игрока карта повёрнута на 180°.
    /// </summary>
    public class MinimapPanel : MonoBehaviour
    {
        const float Size = 230f;
        const float Margin = 12f;

        Texture2D background;
        float halfSize;
        RtsCameraController cameraRig;
        SelectionManager selection;
        int localPlayerId;
        bool flipped;
        bool draggingCamera;
        GUIStyle frame;

        public void Init(Texture2D mapTexture, float mapHalfSize, RtsCameraController rig, SelectionManager selectionManager,
                         int playerId)
        {
            background = mapTexture;
            halfSize = mapHalfSize;
            cameraRig = rig;
            selection = selectionManager;
            localPlayerId = playerId;
            flipped = playerId == 1;
        }

        Rect VirtualRect => new Rect(UIScale.Width - Size - Margin, UIScale.Height - Size - Margin, Size, Size);

        /// <summary>Мировая точка → доля по мини-карте (0..1, Y вниз, как в OnGUI).</summary>
        Vector2 ToMap(Vector3 world)
        {
            float u = (world.x + halfSize) / (halfSize * 2f);
            float v = (world.z + halfSize) / (halfSize * 2f);
            if (flipped)
            {
                u = 1f - u;
                v = 1f - v;
            }
            return new Vector2(u, 1f - v);
        }

        Vector3 ToWorld(Vector2 map)
        {
            float u = map.x, v = 1f - map.y;
            if (flipped)
            {
                u = 1f - u;
                v = 1f - v;
            }
            return new Vector3(u * halfSize * 2f - halfSize, 0f, v * halfSize * 2f - halfSize);
        }

        /// <summary>Курсор над мини-картой? Возвращает долю по карте.</summary>
        bool TryGetMapPoint(out Vector2 map)
        {
            Rect r = UIScale.R(VirtualRect);
            Vector2 mouse = GameInput.MousePosition;
            var gui = new Vector2(mouse.x, Screen.height - mouse.y);
            map = new Vector2((gui.x - r.x) / r.width, (gui.y - r.y) / r.height);
            return r.Contains(gui);
        }

        void Update()
        {
            if (background == null) return;
            bool over = TryGetMapPoint(out Vector2 map);
            if (GameInput.LeftPressed && over) draggingCamera = true;
            if (!GameInput.LeftHeld) draggingCamera = false;
            if (draggingCamera && cameraRig != null)
            {
                map.x = Mathf.Clamp01(map.x);
                map.y = Mathf.Clamp01(map.y);
                cameraRig.JumpTo(ToWorld(map));
            }

            if (over && GameInput.RightPressed && selection != null)
            {
                var ids = new List<int>();
                foreach (Unit u in selection.Selected)
                    if (u != null && u.OwnerId == localPlayerId && !u.IsStructure && u.IsAlive) ids.Add(u.Id);
                if (ids.Count > 0) CommandBus.Issue(new MoveCommand(localPlayerId, ids.ToArray(), ToWorld(map)));
            }
        }

        void OnGUI()
        {
            if (background == null) return;
            Rect vr = VirtualRect;
            Rect r = UIScale.R(vr);
            UIBlocker.Register(UIScale.R(new Rect(vr.x - 4f, vr.y - 4f, vr.width + 8f, vr.height + 8f)));
            if (Event.current.type != EventType.Repaint) return;

            Color old = GUI.color;
            GUI.color = new Color(0f, 0f, 0f, 0.7f);
            GUI.DrawTexture(UIScale.R(new Rect(vr.x - 3f, vr.y - 3f, vr.width + 6f, vr.height + 6f)), Texture2D.whiteTexture);
            GUI.color = Color.white;
            // Текстура рисуется снизу вверх; для второго игрока поворачиваем на 180°.
            Rect uv = flipped ? new Rect(1f, 1f, -1f, -1f) : new Rect(0f, 0f, 1f, 1f);
            GUI.DrawTextureWithTexCoords(r, background, uv);

            // Точки снабжения: кольцо цвета владельца.
            foreach (CapturePoint p in CapturePoint.All)
            {
                Color c = p.OwnerId < 0 ? PlayerColors.Neutral : PlayerColors.For(p.OwnerId);
                Dot(r, p.transform.position, 9f, Color.black);
                Dot(r, p.transform.position, 7f, c);
            }

            // Юниты: свои всегда, чужие — только замеченные.
            foreach (Unit u in Unit.All)
            {
                if (u.IsDead || u.IsHiddenInside) continue;
                bool own = u.OwnerId == localPlayerId;
                if (!own && !VisibilitySystem.IsVisibleTo(localPlayerId, u)) continue;
                float size = u.IsStructure ? 6f : u.Definition.isVehicle ? 4f : 3f;
                Color c = PlayerColors.For(u.OwnerId);
                if (own && u.IsSelected) c = Color.Lerp(c, Color.white, 0.6f);
                Dot(r, u.transform.position, size, c);
            }

            // События: расходящееся мигающее кольцо там, где что-то случилось.
            foreach (var ping in AlertSystem.Pings())
            {
                float pulse = Mathf.Repeat(ping.age * 1.6f, 1f);
                Color pc = ping.color;
                pc.a = 1f - pulse;
                Dot(r, ping.pos, 8f + pulse * 22f, pc);
                Dot(r, ping.pos, 6f, ping.color);
            }

            // Рамка камеры — примерная область, которую видно на экране.
            if (cameraRig != null)
            {
                Vector2 c = ToMap(cameraRig.Focus);
                float w = 70f / (halfSize * 2f) * r.width, h = 45f / (halfSize * 2f) * r.height;
                var cam = new Rect(r.x + c.x * r.width - w / 2f, r.y + c.y * r.height - h / 2f, w, h);
                GUI.color = new Color(1f, 1f, 1f, 0.9f);
                float t = Mathf.Max(1f, UIScale.Px(1.2f));
                GUI.DrawTexture(new Rect(cam.x, cam.y, cam.width, t), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(cam.x, cam.yMax - t, cam.width, t), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(cam.x, cam.y, t, cam.height), Texture2D.whiteTexture);
                GUI.DrawTexture(new Rect(cam.xMax - t, cam.y, t, cam.height), Texture2D.whiteTexture);
            }
            GUI.color = old;
        }

        void Dot(Rect r, Vector3 world, float virtualSize, Color color)
        {
            Vector2 m = ToMap(world);
            float s = UIScale.Px(virtualSize);
            GUI.color = color;
            GUI.DrawTexture(new Rect(r.x + m.x * r.width - s / 2f, r.y + m.y * r.height - s / 2f, s, s), Texture2D.whiteTexture);
        }
    }
}
