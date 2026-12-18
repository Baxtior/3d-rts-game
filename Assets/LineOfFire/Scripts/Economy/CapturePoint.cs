using System.Collections.Generic;
using LineOfFire.Core;
using LineOfFire.Units;
using UnityEngine;

namespace LineOfFire.Economy
{
    /// <summary>
    /// Точка снабжения. Захватывается пехотой: стоять в круге, пока рядом нет врага.
    /// Чужую точку сначала нейтрализуют, потом захватывают. Своя точка даёт снабжение каждую секунду.
    /// </summary>
    public class CapturePoint : MonoBehaviour
    {
        public const float Radius = 12f;
        public const float SupplyPerSecond = 2f;
        const float RatePerUnit = 8f;
        const int MaxCountedUnits = 3;
        const float TickInterval = 0.25f;

        static readonly List<CapturePoint> all = new List<CapturePoint>();
        public static IReadOnlyList<CapturePoint> All => all;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => all.Clear();

        [SerializeField] string displayName = "Точка";

        Renderer flag;
        Renderer disc;
        float timer;

        public string DisplayName => displayName;
        /// <summary>Владелец: id игрока или -1.</summary>
        public int OwnerId { get; private set; } = -1;
        /// <summary>Кто сейчас захватывает нейтральную точку.</summary>
        public int CapturingPlayer { get; private set; } = -1;
        /// <summary>0..100: прогресс захвата (нейтральная) или прочность владения (своя).</summary>
        public float Progress { get; private set; }
        public bool IsContested { get; private set; }

        void OnEnable() => all.Add(this);
        void OnDisable() => all.Remove(this);

        public void Init(string name, Renderer flagRenderer, Renderer discRenderer)
        {
            displayName = name;
            flag = flagRenderer;
            disc = discRenderer;
            Repaint();
        }

        void Update()
        {
            if (!global::LineOfFire.Network.NetSession.IsSimulating) return;
            timer -= Time.deltaTime;
            if (timer > 0f) return;
            timer = TickInterval;
            Tick(TickInterval);
        }

        void Tick(float dt)
        {
            // Кто стоит в круге: пехота в строю, не в машине.
            int presentPlayer = -1;
            int count = 0;
            IsContested = false;
            float radiusSqr = Radius * Radius;
            foreach (Unit u in Unit.All)
            {
                if (!u.IsAlive || !u.IsInfantry || u.IsHiddenInside) continue;
                Vector3 d = u.transform.position - transform.position;
                d.y = 0f;
                if (d.sqrMagnitude > radiusSqr) continue;
                if (presentPlayer < 0) presentPlayer = u.OwnerId;
                else if (presentPlayer != u.OwnerId) IsContested = true;
                if (u.OwnerId == presentPlayer) count++;
            }
            if (IsContested || presentPlayer < 0) return;

            float rate = RatePerUnit * Mathf.Min(count, MaxCountedUnits) * dt;
            int before = OwnerId;

            if (OwnerId == presentPlayer)
            {
                Progress = Mathf.Min(100f, Progress + rate); // восстанавливаем владение
            }
            else if (OwnerId >= 0)
            {
                // Чужая точка: сначала нейтрализуем.
                Progress -= rate;
                if (Progress <= 0f)
                {
                    OwnerId = -1;
                    CapturingPlayer = -1;
                    Progress = 0f;
                }
            }
            else
            {
                if (CapturingPlayer != presentPlayer)
                {
                    // Другой игрок начинал захват — его прогресс сначала сбрасываем.
                    Progress -= rate;
                    if (Progress <= 0f)
                    {
                        CapturingPlayer = presentPlayer;
                        Progress = 0f;
                    }
                }
                else
                {
                    Progress += rate;
                    if (Progress >= 100f)
                    {
                        Progress = 100f;
                        OwnerId = presentPlayer;
                    }
                }
            }

            if (before != OwnerId) Repaint();
        }

        /// <summary>Клиент сетевой игры: состояние точки приходит от хоста.</summary>
        public void ApplyNetState(int owner, int capturing, float progress, bool contested)
        {
            bool repaint = owner != OwnerId;
            OwnerId = owner;
            CapturingPlayer = capturing;
            Progress = progress;
            IsContested = contested;
            if (repaint) Repaint();
        }

        void Repaint()
        {
            Color c = OwnerId < 0 ? new Color(0.85f, 0.85f, 0.85f) : PlayerColors.For(OwnerId);
            if (flag != null) flag.sharedMaterial = Materials.Get(c);
            if (disc != null) disc.sharedMaterial = Materials.GetTransparent(new Color(c.r, c.g, c.b, 0.22f));
        }

        public static int CountOwnedBy(int playerId)
        {
            int n = 0;
            foreach (var p in all)
                if (p.OwnerId == playerId) n++;
            return n;
        }
    }
}
