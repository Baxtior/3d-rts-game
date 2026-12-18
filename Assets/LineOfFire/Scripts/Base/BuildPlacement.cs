using LineOfFire.Commands;
using LineOfFire.Core;
using LineOfFire.Economy;
using LineOfFire.Fortifications;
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

        // Режим окопа: что роем и какие инженеры.
        FortificationDefinition pendingFort;
        int[] fortEngineers;

        public static bool IsActive => instance != null && (instance.pending != null || instance.pendingFort != null);

        /// <summary>Размещение было активно в этом или прошлом кадре (клик уже "съеден").</summary>
        public static bool ConsumedClick => IsActive || (instance != null && Time.frameCount - instance.endedFrame <= 1);

        public static string PendingName => !IsActive ? null
            : instance.pending != null ? instance.pending.displayName : instance.pendingFort.displayName;

        /// <summary>Начать разметку окопа для выбранных инженеров.</summary>
        public static void BeginFortification(string key, int[] engineerIds)
        {
            if (instance == null || engineerIds == null || engineerIds.Length == 0) return;
            FortificationDefinition def = FortificationCatalog.Get(key);
            if (def == null) return;
            instance.Stop();
            instance.pendingFort = def;
            instance.fortEngineers = engineerIds;
            instance.CreateGhost(new Vector3(def.size.x, 0.5f, def.size.y));
        }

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
            UnitDefinition def = UnitCatalog.ForPlayer(instance.playerId, key);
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
            // У казармы и завода своё место внутри базы: закладываем сразу туда, без призрака.
            if (BaseSlots.HasSlot(def.key))
            {
                if (BaseSlots.TryGetForPlayer(playerId, def.key, out BaseSlots.Slot slot))
                    CommandBus.Issue(new BuildCommand(playerId, def.key, slot.position, slot.yaw));
                endedFrame = Time.frameCount;
                return;
            }
            pending = def;
            CreateGhost(def.footprint);
        }

        void CreateGhost(Vector3 size)
        {
            ghost = GameObject.CreatePrimitive(PrimitiveType.Cube);
            ghost.name = "BuildGhost";
            DestroyImmediate(ghost.GetComponent<Collider>());
            ghost.transform.localScale = size;
            ghostRenderer = ghost.GetComponent<Renderer>();
        }

        void Stop()
        {
            if (pending != null || pendingFort != null) endedFrame = Time.frameCount;
            pending = null;
            pendingFort = null;
            fortEngineers = null;
            if (ghost != null) Destroy(ghost);
            ghost = null;
        }

        void Update()
        {
            if (pending == null && pendingFort == null) return;
            if (cam == null) cam = Camera.main;
            if (cam == null) return;

            if (GameInput.CancelPressed || GameInput.RightPressed)
            {
                Stop();
                return;
            }
            if (GameInput.RotatePressed) yaw = (yaw + (pendingFort != null ? 45f : 90f)) % 360f;

            Vector2 mouse = GameInput.MousePosition;
            var ground = new Plane(Vector3.up, Vector3.zero);
            Ray ray = cam.ScreenPointToRay(mouse);
            if (!ground.Raycast(ray, out float enter)) return;
            position = ray.GetPoint(enter);
            // Шаг сетки 1 м — так постройки удобнее ставить рядом.
            position.x = Mathf.Round(position.x);
            position.z = Mathf.Round(position.z);

            float ghostHeight;
            if (pendingFort != null)
            {
                valid = Fortification.IsValid(pendingFort, position, yaw) &&
                        PlayerEconomy.Get(playerId).Supply >= pendingFort.costSupply;
                ghostHeight = 0.5f;
            }
            else
            {
                valid = IsValid(playerId, pending, position, yaw) && PlayerEconomy.CanAfford(playerId, pending);
                ghostHeight = pending.footprint.y;
            }

            ghost.transform.SetPositionAndRotation(position + Vector3.up * ghostHeight * 0.5f,
                                                   Quaternion.Euler(0f, yaw, 0f));
            ghostRenderer.sharedMaterial = Materials.GetTransparent(valid
                ? new Color(0.3f, 1f, 0.4f, 0.35f)
                : new Color(1f, 0.25f, 0.2f, 0.35f));

            if (GameInput.LeftPressed && !UIBlocker.IsOverUI(mouse))
            {
                if (!valid) return;
                bool placed = pendingFort != null
                    ? CommandBus.Issue(new FortifyCommand(playerId, fortEngineers, pendingFort.key, position, yaw))
                    : CommandBus.Issue(new BuildCommand(playerId, pending.key, position, yaw));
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

            // Казарма и завод — только на своём месте в базе штаба, там место подогнано впритык.
            float margin = 1f;
            if (BaseSlots.HasSlot(def.key))
            {
                if (!BaseSlots.TryGet(hq.transform.position, def.key, out BaseSlots.Slot slot) || !BaseSlots.Matches(slot, pos))
                    return false;
                margin = 0.05f;
            }

            // Место должно быть свободно: никаких домов, укрытий, юнитов. Земля не считается.
            Vector3 half = def.footprint * 0.5f + new Vector3(margin, 0f, margin);
            half.y = def.footprint.y * 0.5f;
            Vector3 center = pos + Vector3.up * (half.y + 0.2f);
            Collider[] hits = Physics.OverlapBox(center, half, Quaternion.Euler(0f, yawDegrees, 0f));
            foreach (Collider c in hits)
            {
                if (c.isTrigger) continue;
                Unit other = c.GetComponentInParent<Unit>();
                // Пехота в базе сама разойдётся, стройку она не блокирует; постройки и техника — блокируют.
                if (other != null && (margin > 0.5f || !other.IsInfantry)) return false;
                if (other != null) continue;
                if (c.bounds.max.y > 0.3f) return false;
            }

            // Центр должен быть на проходимой земле, иначе юниты не смогут выйти.
            return NavMesh.SamplePosition(pos, out _, 3f, NavMesh.AllAreas);
        }
    }
}
