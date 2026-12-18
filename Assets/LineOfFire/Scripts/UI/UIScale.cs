using LineOfFire.Core;
using UnityEngine;

namespace LineOfFire.UI
{
    /// <summary>
    /// Масштаб временного интерфейса (OnGUI).
    /// Раньше все размеры были в пикселях, и на мониторах 1440p и 4K текст становился мелким.
    /// Теперь интерфейс рисуется в "виртуальных" единицах экрана высотой около 900:
    /// R() переводит прямоугольник в пиксели, Font() — размер шрифта. Текст остаётся чётким,
    /// потому что шрифт растёт сам, а не растягивается картинкой.
    ///
    /// Ctrl + "=" / Ctrl + "−" — крупнее / мельче (запоминается).
    /// </summary>
    public static class UIScale
    {
        const string PrefsKey = "LineOfFire.UiScale";
        const float ReferenceHeight = 900f;

        static float user = -1f;
        static int lastScreenHeight;
        static float cached = 1f;

        /// <summary>Меняется при смене масштаба: по нему компоненты пересоздают стили.</summary>
        public static int Version { get; private set; }

        static float User
        {
            get
            {
                if (user < 0f) user = PlayerPrefs.GetFloat(PrefsKey, 1f);
                return user;
            }
        }

        /// <summary>Сколько пикселей в одной виртуальной единице.</summary>
        public static float F
        {
            get
            {
                if (Screen.height != lastScreenHeight)
                {
                    lastScreenHeight = Screen.height;
                    Recalculate();
                }
                return cached;
            }
        }

        static void Recalculate()
        {
            float f = Mathf.Max(1f, Screen.height / ReferenceHeight) * User;
            if (!Mathf.Approximately(f, cached)) Version++;
            cached = f;
        }

        /// <summary>Ширина и высота экрана в виртуальных единицах.</summary>
        public static float Width => Screen.width / F;
        public static float Height => Screen.height / F;

        public static Rect R(float x, float y, float w, float h)
        {
            float f = F;
            return new Rect(x * f, y * f, w * f, h * f);
        }

        public static Rect R(Rect r) => R(r.x, r.y, r.width, r.height);

        public static int Font(int size) => Mathf.Max(8, Mathf.RoundToInt(size * F));

        /// <summary>Длина в виртуальных единицах → пиксели (для GUILayout.Height и отступов).</summary>
        public static float Px(float v) => v * F;

        /// <summary>Точка экрана (из WorldToScreenPoint) в виртуальных единицах; z не меняется.</summary>
        public static Vector3 FromScreen(Vector3 screenPoint)
        {
            float f = F;
            return new Vector3(screenPoint.x / f, screenPoint.y / f, screenPoint.z);
        }

        /// <summary>Подпись с тёмной тенью: читается и на светлой земле, и на тёмном тумане.</summary>
        public static void Label(Rect pixelRect, string text, GUIStyle style)
        {
            Color old = style.normal.textColor;
            style.normal.textColor = new Color(0f, 0f, 0f, 0.85f * old.a);
            float o = Mathf.Max(1f, Mathf.Round(F));
            GUI.Label(new Rect(pixelRect.x + o, pixelRect.y + o, pixelRect.width, pixelRect.height), text, style);
            style.normal.textColor = old;
            GUI.Label(pixelRect, text, style);
        }

        /// <summary>Горячие клавиши масштаба. Вызывается из Update интерфейса.</summary>
        public static void HandleInput()
        {
            int delta = GameInput.UiScaleDelta;
            if (delta == 0) return;
            user = Mathf.Clamp(User + delta * 0.1f, 0.6f, 2.5f);
            PlayerPrefs.SetFloat(PrefsKey, user);
            Recalculate();
            Version++;
        }
    }
}
