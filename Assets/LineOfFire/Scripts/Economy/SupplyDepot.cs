using System.Collections.Generic;
using UnityEngine;

namespace LineOfFire.Economy
{
    /// <summary>
    /// Нейтральный склад топлива и боеприпасов. Запас не кончается:
    /// важно не владеть складом, а держать дорогу от него до своего штаба.
    /// </summary>
    [RequireComponent(typeof(Collider))]
    public class SupplyDepot : MonoBehaviour
    {
        static readonly List<SupplyDepot> all = new List<SupplyDepot>();
        public static IReadOnlyList<SupplyDepot> All => all;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => all.Clear();

        public Collider Collider { get; private set; }

        void Awake() => Collider = GetComponent<Collider>();
        void OnEnable() => all.Add(this);
        void OnDisable() => all.Remove(this);

        public static SupplyDepot Nearest(Vector3 position)
        {
            SupplyDepot best = null;
            float bestD = float.MaxValue;
            foreach (var d in all)
            {
                float dist = (d.transform.position - position).sqrMagnitude;
                if (dist < bestD)
                {
                    bestD = dist;
                    best = d;
                }
            }
            return best;
        }
    }
}
