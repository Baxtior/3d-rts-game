using UnityEngine;
#if ENABLE_INPUT_SYSTEM
using UnityEngine.InputSystem;
#endif

namespace LineOfFire.Core
{
    /// <summary>
    /// Единая точка чтения ввода. Работает и с новым Input System, и со старым Input Manager,
    /// поэтому проект не ломается при любой настройке "Active Input Handling".
    /// Позже сюда можно добавить переназначение клавиш.
    /// </summary>
    public static class GameInput
    {
#if ENABLE_INPUT_SYSTEM
        static Mouse M => Mouse.current;
        static Keyboard K => Keyboard.current;

        public static Vector2 MousePosition => M != null ? M.position.ReadValue() : Vector2.zero;
        public static Vector2 MouseDelta => M != null ? M.delta.ReadValue() : Vector2.zero;

        public static bool LeftPressed => M != null && M.leftButton.wasPressedThisFrame;
        public static bool LeftHeld => M != null && M.leftButton.isPressed;
        public static bool LeftReleased => M != null && M.leftButton.wasReleasedThisFrame;
        public static bool RightPressed => M != null && M.rightButton.wasPressedThisFrame;
        public static bool MiddleHeld => M != null && M.middleButton.isPressed;

        /// <summary>Прокрутка колеса в "щелчках": +1 вверх, -1 вниз.</summary>
        public static float Scroll
        {
            get
            {
                if (M == null) return 0f;
                float y = M.scroll.ReadValue().y;
                // На части платформ один щелчок колеса = 120, на других уже нормализован до 1.
                if (Mathf.Abs(y) > 10f) y /= 120f;
                return Mathf.Clamp(y, -3f, 3f);
            }
        }

        public static bool ShiftHeld => K != null && K.shiftKey.isPressed;
        /// <summary>U — высадить десант / выйти из здания.</summary>
        public static bool UnloadPressed => K != null && K.uKey.wasPressedThisFrame;
        public static bool CtrlHeld => K != null && K.ctrlKey.isPressed;
        /// <summary>Esc — отменить размещение постройки.</summary>
        public static bool CancelPressed => K != null && K.escapeKey.wasPressedThisFrame;
        /// <summary>R — повернуть постройку при размещении.</summary>
        public static bool RotatePressed => K != null && K.rKey.wasPressedThisFrame;
        /// <summary>F9 — тест нагрузки: добавить бойцов обеим сторонам (только в одиночной игре).</summary>
        public static bool StressTestPressed => K != null && K.f9Key.wasPressedThisFrame;
        /// <summary>Пробел — камера к последнему оповещению (повтор — к предыдущему).</summary>
        public static bool JumpToAlertPressed => K != null && K.spaceKey.wasPressedThisFrame;
        /// <summary>F1–F3 — способности генерала (index 0..2).</summary>
        public static bool AbilityPressed(int index) => K != null && (
            index == 0 ? K.f1Key.wasPressedThisFrame :
            index == 1 ? K.f2Key.wasPressedThisFrame :
            index == 2 && K.f3Key.wasPressedThisFrame);
        /// <summary>Ctrl + "=" / Ctrl + "−" (или + / − на цифровой клавиатуре): масштаб интерфейса. +1, −1 или 0.</summary>
        public static int UiScaleDelta
        {
            get
            {
                if (K == null) return 0;
                if (K.numpadPlusKey.wasPressedThisFrame || (CtrlHeld && K.equalsKey.wasPressedThisFrame)) return 1;
                if (K.numpadMinusKey.wasPressedThisFrame || (CtrlHeld && K.minusKey.wasPressedThisFrame)) return -1;
                return 0;
            }
        }

        public static Vector2 PanAxis
        {
            get
            {
                if (K == null) return Vector2.zero;
                float x = (K.dKey.isPressed || K.rightArrowKey.isPressed ? 1f : 0f)
                        - (K.aKey.isPressed || K.leftArrowKey.isPressed ? 1f : 0f);
                float y = (K.wKey.isPressed || K.upArrowKey.isPressed ? 1f : 0f)
                        - (K.sKey.isPressed || K.downArrowKey.isPressed ? 1f : 0f);
                return new Vector2(x, y);
            }
        }

        /// <summary>Q / E: поворот камеры.</summary>
        public static float RotateAxis
        {
            get
            {
                if (K == null) return 0f;
                return (K.eKey.isPressed ? 1f : 0f) - (K.qKey.isPressed ? 1f : 0f);
            }
        }

        /// <summary>Нажата цифра 1..9 в этом кадре.</summary>
        public static bool DigitPressed(int digit)
        {
            if (K == null || digit < 1 || digit > 9) return false;
            return K[Key.Digit1 + (digit - 1)].wasPressedThisFrame;
        }
#else
        public static Vector2 MousePosition => Input.mousePosition;
        public static Vector2 MouseDelta => new Vector2(Input.GetAxisRaw("Mouse X"), Input.GetAxisRaw("Mouse Y")) * 10f;

        public static bool LeftPressed => Input.GetMouseButtonDown(0);
        public static bool LeftHeld => Input.GetMouseButton(0);
        public static bool LeftReleased => Input.GetMouseButtonUp(0);
        public static bool RightPressed => Input.GetMouseButtonDown(1);
        public static bool MiddleHeld => Input.GetMouseButton(2);

        public static float Scroll => Mathf.Clamp(Input.mouseScrollDelta.y, -3f, 3f);

        public static bool ShiftHeld => Input.GetKey(KeyCode.LeftShift) || Input.GetKey(KeyCode.RightShift);
        public static bool UnloadPressed => Input.GetKeyDown(KeyCode.U);
        public static bool CtrlHeld => Input.GetKey(KeyCode.LeftControl) || Input.GetKey(KeyCode.RightControl);
        public static bool CancelPressed => Input.GetKeyDown(KeyCode.Escape);
        public static bool RotatePressed => Input.GetKeyDown(KeyCode.R);
        public static bool StressTestPressed => Input.GetKeyDown(KeyCode.F9);
        public static bool JumpToAlertPressed => Input.GetKeyDown(KeyCode.Space);
        public static bool AbilityPressed(int index) => index >= 0 && index <= 2 && Input.GetKeyDown(KeyCode.F1 + index);
        public static int UiScaleDelta
        {
            get
            {
                if (Input.GetKeyDown(KeyCode.KeypadPlus) || (CtrlHeld && Input.GetKeyDown(KeyCode.Equals))) return 1;
                if (Input.GetKeyDown(KeyCode.KeypadMinus) || (CtrlHeld && Input.GetKeyDown(KeyCode.Minus))) return -1;
                return 0;
            }
        }

        public static Vector2 PanAxis
        {
            get
            {
                float x = (Input.GetKey(KeyCode.D) || Input.GetKey(KeyCode.RightArrow) ? 1f : 0f)
                        - (Input.GetKey(KeyCode.A) || Input.GetKey(KeyCode.LeftArrow) ? 1f : 0f);
                float y = (Input.GetKey(KeyCode.W) || Input.GetKey(KeyCode.UpArrow) ? 1f : 0f)
                        - (Input.GetKey(KeyCode.S) || Input.GetKey(KeyCode.DownArrow) ? 1f : 0f);
                return new Vector2(x, y);
            }
        }

        public static float RotateAxis => (Input.GetKey(KeyCode.E) ? 1f : 0f) - (Input.GetKey(KeyCode.Q) ? 1f : 0f);

        public static bool DigitPressed(int digit)
        {
            if (digit < 1 || digit > 9) return false;
            return Input.GetKeyDown(KeyCode.Alpha1 + (digit - 1));
        }
#endif
    }
}
