using System.Collections.Generic;
using LineOfFire.Combat;
using LineOfFire.Units;
using UnityEngine;

namespace LineOfFire.Visibility
{
    /// <summary>
    /// Туман войны на уровне симуляции: кто кого видит.
    /// Каждые 0.2 с для каждого игрока считается набор видимых вражеских юнитов:
    /// враг виден, если хотя бы один свой юнит находится в пределах дальности обзора
    /// и между ними есть прямая видимость. Стрелять можно только по видимым целям.
    /// Невидимые для локального игрока враги скрываются с экрана.
    /// </summary>
    public class VisibilitySystem : MonoBehaviour
    {
        const float UpdateInterval = 0.2f;

        static VisibilitySystem instance;

        [SerializeField] int localPlayerId;

        readonly Dictionary<int, HashSet<int>> visibleByPlayer = new Dictionary<int, HashSet<int>>();
        // Постройки врага, которые игрок уже видел: в тумане остаётся их «призрак» — последнее,
        // что знала разведка. Что за ними происходит сейчас, неизвестно.
        readonly Dictionary<int, HashSet<int>> structuresSeen = new Dictionary<int, HashSet<int>>();

        /// <summary>
        /// Знает ли игрок об этом юните: видит его сейчас или однажды разведал постройку.
        /// Для отрисовки и мини-карты; стрелять можно только по видимым (IsVisibleTo).
        /// </summary>
        public static bool IsKnownTo(int player, Unit target)
        {
            if (IsVisibleTo(player, target)) return true;
            return target != null && target.IsStructure && instance != null &&
                   instance.structuresSeen.TryGetValue(player, out var seen) && seen.Contains(target.Id);
        }
        float timer;

        public static VisibilitySystem Instance => instance;
        public int LocalPlayerId => localPlayerId;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => instance = null;

        public void Init(int localPlayer) => localPlayerId = localPlayer;

        void Awake() => instance = this;

        void OnDestroy()
        {
            if (instance == this) instance = null;
        }

        void Start() => Recompute();

        void Update()
        {
            timer -= Time.deltaTime;
            if (timer > 0f) return;
            timer = UpdateInterval;
            Recompute();
        }

        /// <summary>Видит ли игрок player юнит target. Свои юниты видны всегда.</summary>
        public static bool IsVisibleTo(int player, Unit target)
        {
            if (target == null) return false;
            if (target.OwnerId == player) return true;
            if (instance == null) return true; // система не запущена — тумана нет
            return instance.visibleByPlayer.TryGetValue(player, out var set) && set.Contains(target.Id);
        }

        // Кэш позиций на время одного пересчёта: обращение к transform в двойном цикле дорогое.
        Vector3[] positions = new Vector3[0];

        void Recompute()
        {
            foreach (var set in visibleByPlayer.Values) set.Clear();

            var units = Unit.All;
            int count = units.Count;
            if (positions.Length < count) positions = new Vector3[count * 2];
            for (int i = 0; i < count; i++) positions[i] = units[i].transform.position;

            for (int i = 0; i < count; i++)
            {
                Unit observer = units[i];
                // Наблюдают бойцы в строю, в том числе из окон; десант в машине — нет.
                if (!observer.CanObserve) continue;
                if (!visibleByPlayer.TryGetValue(observer.OwnerId, out var set))
                {
                    set = new HashSet<int>();
                    visibleByPlayer[observer.OwnerId] = set;
                }

                float range = observer.SightRange;
                float rangeSqr = range * range;
                Vector3 from = positions[i];
                for (int j = 0; j < count; j++)
                {
                    Vector3 d = positions[j] - from;
                    // Сначала дешёвая проверка дистанции, потом всё остальное.
                    if (d.x * d.x + d.z * d.z > rangeSqr) continue;
                    Unit target = units[j];
                    // Раненых тоже видно: они лежат на поле боя.
                    if (!observer.IsEnemyOf(target) || target.IsDead) continue;
                    if (set.Contains(target.Id)) continue; // уже видит кто-то другой
                    if (target.IsInside && !target.Container.OccupantsTargetable) continue;
                    if (LineOfSight.Check(observer, target)) set.Add(target.Id);
                }
            }

            // Разведка с воздуха: всё в круге видно владельцу, даже за домами.
            foreach (var zone in global::LineOfFire.Abilities.RevealZone.All)
            {
                if (!visibleByPlayer.TryGetValue(zone.Owner, out var set))
                {
                    set = new HashSet<int>();
                    visibleByPlayer[zone.Owner] = set;
                }
                float r2 = zone.Radius * zone.Radius;
                for (int j = 0; j < count; j++)
                {
                    Unit target = units[j];
                    if (target.OwnerId == zone.Owner || target.IsDead) continue;
                    if (target.IsInside && !target.Container.OccupantsTargetable) continue;
                    Vector3 d = positions[j] - zone.Center;
                    if (d.x * d.x + d.z * d.z <= r2) set.Add(target.Id);
                }
            }

            foreach (var pair in visibleByPlayer)
            {
                if (!structuresSeen.TryGetValue(pair.Key, out var seen))
                    structuresSeen[pair.Key] = seen = new HashSet<int>();
                foreach (Unit u in units)
                    if (u.IsStructure && pair.Value.Contains(u.Id)) seen.Add(u.Id);
            }

            // Показ на экране для локального игрока: видимое и разведанные постройки.
            foreach (Unit u in units)
                u.SetRenderVisible(IsKnownTo(localPlayerId, u));
        }
    }
}
