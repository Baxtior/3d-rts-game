using LineOfFire.Commands;
using LineOfFire.Core;
using LineOfFire.Economy;
using LineOfFire.UI;
using LineOfFire.Units;
using UnityEngine;
using UnityEngine.AI;

namespace LineOfFire.Base
{
    /// <summary>
    /// Размещение постройки: полупрозрачный "призрак" идёт за курсором.
    /// Зелёный — можно ставить, красный — нельзя. ЛКМ — заложить (с Shift — ещё одну),
    /// R — повернуть на 90°, ПКМ или Esc — отменить.
    /// Строить можно только рядом со своим штабом и на свободном ровном месте.
    /// </summary>
    public class BuildPlacement : MonoBehaviour
    {
        public const float MaxDistanceFromHq = 70f;

        static BuildPlacement instance;

        [SerializeField] Camera cam;
        [SerializeField] int playerId;

        UnitDefinition pending;
        GameObject ghost;
        Renderer ghostRenderer;
        float yaw;
        bool valid;
        Vector3 position;
        /// <summary>Кадр, в котором размещение закончилось: в этом кадре клик не должен выделять юнитов.</summary>
        int endedFrame = -10;

        public static bool IsActive => instance != null && instance.pending != null;

        /// <summary>Размещение было активно в этом или прошлом кадре (клик уже "съеден").</summary>
        public static bool ConsumedClick => IsActive || (instance != null && Time.frameCount - instance.endedFrame <= 1);

        public static string PendingName => IsActive ? instance.pending.displayName : null;

        public void Init(Camera camera, int player)
        {
            cam = camera;
            playerId = player;
            instance = this;
        }

        void Awake()
        {
            if (instance == null) instance = this;
        }

        void OnDestroy()
        {
            if (instance == this) instance = null;
        }

        public static void Begin(string key)
        {
            if (instance == null) return;
            UnitDefinition def = UnitCatalog.Get(key);
            if (def == null || !def.isStructure) return;
            instance.StartPlacing(def);
        }

        public static void CancelActive()
        {
            if (instance != null) instance.Stop();
        }

        void StartPlacing(UnitDefinition def)
        {
            Stop();
            pending = def;
            ghost = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ghost.name = "BuildGhost";
            DestroyImmediate(ghost.GetComponent<Collider>());
            ghost.transform.localScale = def.footprint;
            ghostRenderer = ghost.GetComponent<Renderer>();
        }

        void Stop()
        {
            if (pending != null) endedFrame = Time.frameCount;
            pending = null;
            if (ghost != null) Destroy(ghost);
            ghost = null;
        }

        void Update()
        {
            if (pending == null) return;
            if (cam == null) cam = Camera.main;
            if (cam == null) return;

            if (GameInput.CancelPressed || GameInput.RightPressed)
            {
                Stop();
                return;
            }
            if (GameInput.RotatePressed) yaw = (yaw + 90f) % 360f;

            Vector2 mouse = GameInput.MousePosition;
            var ground = new Plane(Vector3.up, Vector3.zero);
            Ray ray = cam.ScreenPointToRay(mouse);
            if (!ground.Raycast(ray, out float enter)) return;
            position = ray.GetPoint(enter);
            // Шаг сетки 1 м — так постройки удобнее ставить рядом.
            position.x = Mathf.Round(position.x);
            position.z = Mathf.Round(position.z);

            valid = IsValid(playerId, pending, position, yaw) && PlayerEconomy.CanAfford(playerId, pending);

            ghost.transform.SetPositionAndRotation(position + Vector3.up * pending.footprint.y * 0.5f,
                                                   Quaternion.Euler(0f, yaw, 0f));
            ghostRenderer.sharedMaterial = Materials.GetTransparent(valid
                ? new Color(0.3f, 1f, 0.4f, 0.35f)
                : new Color(1f, 0.25f, 0.2f, 0.35f));

            if (GameInput.LeftPressed && !UIBlocker.IsOverUI(mouse))
            {
                if (!valid) return;
                bool placed = CommandBus.Issue(new BuildCommand(playerId, pending.key, position, yaw));
                if (placed && !GameInput.ShiftHeld) Stop();
            }
        }

        /// <summary>
        /// Можно ли заложить постройку. Та же проверка выполняется в CommandBus,
        /// поэтому неправильный приказ (в том числе по сети) ничего не построит.
        /// </summary>
        public static bool IsValid(int player, UnitDefinition def, Vector3 pos, float yawDegrees)
        {
            Unit hq = StructureUtil.FindHeadquarters(player);
            if (hq == null) return false;
            Vector3 flat = pos - hq.transform.position;
            flat.y = 0f;
            if (flat.magnitude > MaxDistanceFromHq) return false;

            // Место должно быть свободно: никаких домов, укрытий, юнитов. Земля не считается.
            Vector3 half = def.footprint * 0.5f + new Vector3(1f, 0f, 1f);
            half.y = def.footprint.y * 0.5f;
            Vector3 center = pos + Vector3.up * (half.y + 0.2f);
            Collider[] hits = Physics.OverlapBox(center, half, Quaternion.Euler(0f, yawDegrees, 0f));
            foreach (Collider c in hits)
            {
                if (c.isTrigger) continue;
                if (c.GetComponentInParent<Unit>() != null) return false;
                if (c.bounds.max.y > 0.3f) return false;
            }

            // Центр должен быть на проходимой земле, иначе юниты не смогут выйти.
            return NavMesh.SamplePosition(pos, out _, 3f, NavMesh.AllAreas);
        }
    }
}
