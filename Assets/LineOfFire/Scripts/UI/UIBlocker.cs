using System.Collections.Generic;
using UnityEngine;

namespace LineOfFire.UI
{
    /// <summary>
    /// Прямоугольники экранного интерфейса (в координатах OnGUI, Y сверху).
    /// Пока курсор над панелью, клики не уходят в мир: не снимают выделение и не отдают приказы.
    /// Панели заново регистрируют свои прямоугольники в каждом OnGUI.
    /// </summary>
    public static class UIBlocker
    {
        static readonly List<Rect> rects = new List<Rect>();
        static int frame = -1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            rects.Clear();
            frame = -1;
        }

        public static void Register(Rect guiRect)
        {
            if (frame != Time.frameCount)
            {
                rects.Clear();
                frame = Time.frameCount;
            }
            rects.Add(guiRect);
        }

        /// <summary>Курсор (в экранных координатах, Y снизу) над панелью?</summary>
        public static bool IsOverUI(Vector2 screenPos)
        {
            // Прямоугольники прошлого кадра ещё действуют: OnGUI идёт после Update.
            if (Time.frameCount - frame > 2) return false;
            Vector2 gui = new Vector2(screenPos.x, Screen.height - screenPos.y);
            foreach (Rect r in rects)
                if (r.Contains(gui)) return true;
            return false;
        }
    }
}
