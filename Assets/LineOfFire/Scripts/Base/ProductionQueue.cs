using System.Collections.Generic;
using LineOfFire.Economy;
using LineOfFire.Network;
using LineOfFire.Units;
using UnityEngine;

namespace LineOfFire.Base
{
    /// <summary>
    /// Очередь найма в постройке. Стоимость списывается при постановке в очередь
    /// и возвращается при отмене. Готовый юнит выходит со стороны точки сбора и идёт к ней.
    /// </summary>
    [RequireComponent(typeof(Unit))]
    public class ProductionQueue : MonoBehaviour
    {
        public const int MaxQueue = 5;

        readonly List<string> queue = new List<string>();
        Unit self;
        float progress;

        public IReadOnlyList<string> Queue => queue;
        public bool HasRallyPoint { get; private set; }
        public Vector3 RallyPoint { get; private set; }

        /// <summary>Готовность первого в очереди, 0..1.</summary>
        public float Progress
        {
            get
            {
                if (queue.Count == 0) return 0f;
                var def = UnitCatalog.Get(queue[0], self.Faction);
                return def == null ? 0f : Mathf.Clamp01(progress / Mathf.Max(0.1f, def.buildTime));
            }
        }

        void Awake() => self = GetComponent<Unit>();

        public bool CanProduce(string key)
        {
            foreach (string k in self.Definition.produces)
                if (k == key) return true;
            return false;
        }

        public bool TryEnqueue(string key)
        {
            if (!self.IsAlive || !self.IsConstructed || !CanProduce(key) || queue.Count >= MaxQueue) return false;
            UnitDefinition def = UnitCatalog.Get(key, self.Faction);
            if (!PlayerEconomy.TrySpend(self.OwnerId, def)) return false;
            queue.Add(key);
            return true;
        }

        public void Cancel(int index)
        {
            if (index < 0 || index >= queue.Count) return;
            PlayerEconomy.Refund(self.OwnerId, UnitCatalog.Get(queue[index], self.Faction));
            if (index == 0) progress = 0f;
            queue.RemoveAt(index);
        }

        public void SetRallyPoint(Vector3 point)
        {
            RallyPoint = point;
            HasRallyPoint = true;
        }

        /// <summary>Клиент сетевой игры: очередь и прогресс приходят от хоста.</summary>
        public void ApplyNetState(IList<string> keys, float progress01, bool hasRally, Vector3 rally)
        {
            queue.Clear();
            queue.AddRange(keys);
            UnitDefinition def = queue.Count > 0 ? UnitCatalog.Get(queue[0], self.Faction) : null;
            progress = def != null ? progress01 * def.buildTime : 0f;
            HasRallyPoint = hasRally;
            RallyPoint = rally;
        }

        void Update()
        {
            if (!NetSession.IsSimulating) return;
            if (!self.IsAlive || !self.IsConstructed || queue.Count == 0) return;
            UnitDefinition def = UnitCatalog.Get(queue[0], self.Faction);
            if (def == null)
            {
                queue.RemoveAt(0);
                return;
            }

            progress += Time.deltaTime;
            if (progress < def.buildTime) return;

            progress = 0f;
            queue.RemoveAt(0);
            Spawn(def);
        }

        void Spawn(UnitDefinition def)
        {
            Vector3 towards = HasRallyPoint ? RallyPoint : transform.position + transform.forward * 20f;
            Vector3 exit = StructureUtil.ExitPoint(self, towards, def.isVehicle ? 4f : 2f);
            Vector3 facing = towards - exit;
            Unit unit = UnitFactory.Create(def, self.Faction, self.OwnerId, exit, facing);
            if (HasRallyPoint && unit.Brain != null) unit.Brain.OnMoveOrder(RallyPoint, facing);
        }
    }
}
