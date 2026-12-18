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

        void Recompute()
        {
            foreach (var set in visibleByPlayer.Values) set.Clear();

            var units = Unit.All;
            for (int i = 0; i < units.Count; i++)
            {
                Unit observer = units[i];
                // Наблюдают бойцы в строю, в том числе из окон; десант в машине — нет.
                if (!observer.CanObserve) continue;
                if (!visibleByPlayer.TryGetValue(observer.OwnerId, out var set))
                {
                    set = new HashSet<int>();
                    visibleByPlayer[observer.OwnerId] = set;
                }

                float rangeSqr = observer.SightRange * observer.SightRange;
                for (int j = 0; j < units.Count; j++)
                {
                    Unit target = units[j];
                    // Раненых тоже видно: они лежат на поле боя.
                    if (!observer.IsEnemyOf(target) || target.IsDead) continue;
                    if (target.IsInside && !target.Container.OccupantsTargetable) continue;
                    if (set.Contains(target.Id)) continue; // уже видит кто-то другой
                    if ((target.transform.position - observer.transform.position).sqrMagnitude > rangeSqr) continue;
                    if (LineOfSight.Check(observer, target)) set.Add(target.Id);
                }
            }

            // Показ на экране для локального игрока.
            foreach (Unit u in units)
                u.SetRenderVisible(IsVisibleTo(localPlayerId, u));
        }
    }
}
