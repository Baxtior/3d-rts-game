using LineOfFire.Core;
using UnityEngine;

namespace LineOfFire.CameraControl
{
    /// <summary>
    /// Камера RTS. Объект с этим скриптом — точка на земле (pivot), камера — его дочерний объект.
    /// WASD / стрелки / край экрана — движение, Q/E или средняя кнопка — поворот, колесо — зум.
    /// При приближении камера опускается и смотрит более полого, при отдалении — сверху.
    /// </summary>
    public class RtsCameraController : MonoBehaviour
    {
        [Header("Ссылки")]
        [SerializeField] Camera cam;

        [Header("Движение")]
        [SerializeField] float panSpeed = 60f;
        [SerializeField] bool edgePan = true;
        [SerializeField] float edgeSize = 12f;
        [SerializeField] Vector2 boundsMin = new Vector2(-200f, -200f);
        [SerializeField] Vector2 boundsMax = new Vector2(200f, 200f);

        [Header("Поворот")]
        [SerializeField] float rotateSpeed = 100f;
        [SerializeField] float mouseRotateSensitivity = 0.25f;

        [Header("Зум")]
        [SerializeField] float minHeight = 8f;
        [SerializeField] float maxHeight = 90f;
        [SerializeField] float minPitch = 35f;
        [SerializeField] float maxPitch = 70f;
        [SerializeField] float zoomStep = 0.08f;
        [SerializeField, Range(0f, 1f)] float zoom = 0.45f;

        [Header("Сглаживание")]
        [SerializeField] float smoothing = 12f;

        Vector3 targetPosition;
        float targetYaw;
        float targetZoom;
        float yaw;

        public Camera Camera => cam;

        /// <summary>Перелететь к точке (клик по мини-карте).</summary>
        public void JumpTo(Vector3 point)
        {
            targetPosition.x = Mathf.Clamp(point.x, boundsMin.x, boundsMax.x);
            targetPosition.z = Mathf.Clamp(point.z, boundsMin.y, boundsMax.y);
        }

        /// <summary>Куда смотрит камера (точка на земле в центре экрана, без сглаживания).</summary>
        public Vector3 Focus => targetPosition;
        public float Yaw => yaw;

        public void Init(Camera camera, Vector2 min, Vector2 max)
        {
            cam = camera;
            boundsMin = min;
            boundsMax = max;
        }

        void Start()
        {
            if (cam == null) cam = GetComponentInChildren<Camera>();
            if (cam != null && cam.transform.parent != transform)
                cam.transform.SetParent(transform, false);

            targetPosition = transform.position;
            yaw = targetYaw = transform.eulerAngles.y;
            targetZoom = zoom;
            ApplyCameraTransform();
        }

        void LateUpdate()
        {
            // unscaledDeltaTime: камера работает и на паузе.
            float dt = Time.unscaledDeltaTime;

            // --- Зум ---
            targetZoom = Mathf.Clamp01(targetZoom - GameInput.Scroll * zoomStep);

            // --- Поворот ---
            float rotate = GameInput.RotateAxis * rotateSpeed * dt;
            if (GameInput.MiddleHeld) rotate += GameInput.MouseDelta.x * mouseRotateSensitivity;
            targetYaw += rotate;

            // --- Движение ---
            Vector2 pan = GameInput.PanAxis;
            if (edgePan && Application.isFocused && !GameInput.MiddleHeld) pan += EdgePanAxis();
            pan = Vector2.ClampMagnitude(pan, 1f);

            // На большой высоте движемся быстрее.
            float speed = panSpeed * Mathf.Lerp(0.4f, 1.8f, zoom);
            Quaternion yawRot = Quaternion.Euler(0f, targetYaw, 0f);
            Vector3 move = yawRot * new Vector3(pan.x, 0f, pan.y);
            targetPosition += move * speed * dt;
            targetPosition.x = Mathf.Clamp(targetPosition.x, boundsMin.x, boundsMax.x);
            targetPosition.z = Mathf.Clamp(targetPosition.z, boundsMin.y, boundsMax.y);

            // --- Сглаживание ---
            float k = 1f - Mathf.Exp(-smoothing * dt);
            transform.position = Vector3.Lerp(transform.position, targetPosition, k);
            yaw = Mathf.LerpAngle(yaw, targetYaw, k);
            zoom = Mathf.Lerp(zoom, targetZoom, k);
            transform.rotation = Quaternion.Euler(0f, yaw, 0f);

            ApplyCameraTransform();
        }

        Vector2 EdgePanAxis()
        {
            Vector2 m = GameInput.MousePosition;
            // Мышь за пределами окна — не двигаем.
            if (m.x < 0 || m.y < 0 || m.x > Screen.width || m.y > Screen.height) return Vector2.zero;

            Vector2 axis = Vector2.zero;
            if (m.x <= edgeSize) axis.x = -1f;
            else if (m.x >= Screen.width - edgeSize) axis.x = 1f;
            if (m.y <= edgeSize) axis.y = -1f;
            else if (m.y >= Screen.height - edgeSize) axis.y = 1f;
            return axis;
        }

        void ApplyCameraTransform()
        {
            if (cam == null) return;
            float height = Mathf.Lerp(minHeight, maxHeight, zoom);
            float pitch = Mathf.Lerp(minPitch, maxPitch, zoom);
            float back = height / Mathf.Tan(pitch * Mathf.Deg2Rad);
            cam.transform.localPosition = new Vector3(0f, height, -back);
            cam.transform.localRotation = Quaternion.Euler(pitch, 0f, 0f);
        }
    }
}
