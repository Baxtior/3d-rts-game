using System.Collections.Generic;
using System.IO;
using LineOfFire.Base;
using LineOfFire.Containers;
using LineOfFire.Economy;
using LineOfFire.Fortifications;
using LineOfFire.Units;
using UnityEngine;

namespace LineOfFire.Network
{
    /// <summary>Версия сетевого протокола: у хоста и клиента должна совпадать.</summary>
    public static class NetProtocolInfo
    {
        public const int Version = 8;
    }

    /// <summary>Формат данных, общий для хоста и клиента.</summary>
    static class NetProtocol
    {
        public const byte ContainerNone = 0;
        public const byte ContainerBuilding = 1;
        public const byte ContainerVehicle = 2;
    }

    /// <summary>
    /// Хост: сообщает клиенту о появлении и гибели юнитов, о выстрелах,
    /// 10 раз в секунду рассылает состояние боя и выполняет приказы клиента.
    /// </summary>
    public class NetHostSync : MonoBehaviour
    {
        const float SnapshotInterval = 0.1f;

        NetConnection connection;
        float timer;

        public void Init(NetConnection conn)
        {
            connection = conn;
            Unit.Spawned += OnSpawned;
            Unit.Died += OnDied;
            UnitCombat.Fired += OnFired;
            Fortification.Created += OnFortCreated;
            global::LineOfFire.Abilities.GeneralAbilities.Activated += OnAbility;
        }

        void OnAbility(int owner, global::LineOfFire.Abilities.AbilityType type, Vector3 position)
        {
            connection.Send(MessageType.AbilityFx, w =>
            {
                w.Write(owner);
                w.Write((byte)type);
                NetCommands.WriteVector(w, position);
            });
        }

        void OnFortCreated(Fortification f)
        {
            connection.Send(MessageType.FortSpawn, w =>
            {
                w.Write(f.Id);
                w.Write(f.OwnerId);
                w.Write(f.Definition.key);
                NetCommands.WriteVector(w, f.Position);
                w.Write(f.transform.eulerAngles.y);
            });
        }

        void OnDestroy()
        {
            Unit.Spawned -= OnSpawned;
            Unit.Died -= OnDied;
            UnitCombat.Fired -= OnFired;
            Fortification.Created -= OnFortCreated;
            global::LineOfFire.Abilities.GeneralAbilities.Activated -= OnAbility;
        }

        void OnSpawned(Unit u)
        {
            connection.Send(MessageType.Spawn, w =>
            {
                w.Write(u.Id);
                w.Write(u.Definition.key ?? "");
                w.Write(u.DisplayName ?? "");
                w.Write((int)u.Faction);
                w.Write(u.OwnerId);
                NetCommands.WriteVector(w, u.transform.position);
                w.Write(u.transform.eulerAngles.y);
            });
        }

        void OnDied(Unit u) => connection.Send(MessageType.Death, w => w.Write(u.Id));

        void OnFired(Unit shooter, Vector3 from, Vector3 to)
        {
            connection.Send(MessageType.Shot, w =>
            {
                w.Write(shooter.Id);
                NetCommands.WriteVector(w, from);
                NetCommands.WriteVector(w, to);
            });
        }

        void Update()
        {
            while (connection.TryReceive(out byte[] message))
            {
                var type = (MessageType)message[0];
                using (var r = new BinaryReader(new MemoryStream(message, 1, message.Length - 1)))
                {
                    try
                    {
                        if (type == MessageType.Command) NetCommands.Execute(r, NetSession.ClientPlayerId);
                        else if (type == MessageType.Bye) connection.Close();
                    }
                    catch (System.Exception e)
                    {
                        Debug.LogWarning($"[Net] Ошибка в приказе клиента: {e.Message}");
                    }
                }
            }

            timer -= Time.deltaTime;
            if (timer > 0f || !connection.IsConnected) return;
            timer = SnapshotInterval;
            connection.Send(MessageType.Snapshot, WriteSnapshot);
        }

        static void WriteSnapshot(BinaryWriter w)
        {
            // Ресурсы и итог боя.
            for (int p = 0; p < 2; p++)
            {
                PlayerEconomy.Stock s = PlayerEconomy.Get(p);
                w.Write(s.Supply);
                w.Write(s.Fuel);
                w.Write(s.SupplyIncome);
                w.Write(BattleRules.DominationSeconds(p));
            }
            w.Write(BattleRules.WinnerId);
            w.Write(BattleRules.Reason ?? "");

            // Точки снабжения (на обоих компьютерах созданы в одном порядке).
            w.Write(CapturePoint.All.Count);
            foreach (CapturePoint cp in CapturePoint.All)
            {
                w.Write(cp.OwnerId);
                w.Write(cp.CapturingPlayer);
                w.Write(cp.Progress);
                w.Write(cp.IsContested);
            }

            // Юниты.
            var units = Unit.All;
            int count = 0;
            foreach (Unit u in units)
                if (!u.IsDead) count++;
            w.Write(count);
            foreach (Unit u in units)
            {
                if (u.IsDead) continue;
                w.Write(u.Id);
                NetCommands.WriteVector(w, u.transform.position);
                w.Write(u.transform.eulerAngles.y);
                w.Write(u.Health);
                w.Write(u.IsWounded);
                w.Write(u.Suppression);
                w.Write(u.ConstructionProgress);
                w.Write((byte)u.Stance);
                UnitContainer c = u.Container;
                if (c == null) w.Write(NetProtocol.ContainerNone);
                else if (c is VehicleTransport vt)
                {
                    w.Write(NetProtocol.ContainerVehicle);
                    w.Write(vt.GetComponent<Unit>().Id);
                }
                else
                {
                    w.Write(NetProtocol.ContainerBuilding);
                    w.Write(c.Id);
                }
            }

            // Очереди найма.
            var queues = new List<ProductionQueue>();
            foreach (Unit u in units)
            {
                if (u.IsDead || !u.IsStructure) continue;
                var q = u.GetComponent<ProductionQueue>();
                if (q != null) queues.Add(q);
            }
            w.Write(queues.Count);
            foreach (ProductionQueue q in queues)
            {
                w.Write(q.GetComponent<Unit>().Id);
                w.Write(q.Queue.Count);
                foreach (string key in q.Queue) w.Write(key);
                w.Write(q.Progress);
                w.Write(q.HasRallyPoint);
                NetCommands.WriteVector(w, q.RallyPoint);
            }

            // Окопы: прогресс рытья.
            w.Write(Fortification.All.Count);
            foreach (Fortification f in Fortification.All)
            {
                w.Write(f.Id);
                w.Write(f.Progress);
            }

            // Очки командования и перезарядки способностей.
            global::LineOfFire.Abilities.GeneralAbilities.WriteState(w);
        }
    }

    /// <summary>
    /// Клиент: создаёт юниты по сообщениям хоста и применяет присланное состояние.
    /// Своей симуляции у клиента нет (см. NetSession.IsSimulating).
    /// </summary>
    public class NetClientSync : MonoBehaviour
    {
        NetConnection connection;
        readonly List<string> keysBuffer = new List<string>();

        public void Init(NetConnection conn) => connection = conn;

        void Update()
        {
            // За кадр разбираем всё, что пришло: снимки идут 10 раз в секунду.
            while (connection.TryReceive(out byte[] message))
            {
                var type = (MessageType)message[0];
                using (var r = new BinaryReader(new MemoryStream(message, 1, message.Length - 1)))
                {
                    try
                    {
                        switch (type)
                        {
                            case MessageType.Spawn: ReadSpawn(r); break;
                            case MessageType.Death: ReadDeath(r); break;
                            case MessageType.AbilityFx: ReadAbilityFx(r); break;
                            case MessageType.Shot: ReadShot(r); break;
                            case MessageType.Snapshot: ReadSnapshot(r); break;
                            case MessageType.FortSpawn: ReadFortSpawn(r); break;
                            case MessageType.Bye: connection.Close(); break;
                        }
                    }
                    catch (System.Exception e)
                    {
                        Debug.LogWarning($"[Net] Ошибка в сообщении {type}: {e.Message}");
                    }
                }
            }
        }

        static void ReadSpawn(BinaryReader r)
        {
            int id = r.ReadInt32();
            string key = r.ReadString();
            string name = r.ReadString();
            var faction = (Faction)r.ReadInt32();
            int owner = r.ReadInt32();
            Vector3 pos = NetCommands.ReadVector(r);
            float yaw = r.ReadSingle();

            if (Unit.TryGet(id, out _)) return;
            UnitDefinition def = UnitCatalog.Get(key, faction);
            if (def == null)
            {
                Debug.LogWarning($"[Net] Неизвестный юнит '{key}'");
                return;
            }
            if (!string.IsNullOrEmpty(name)) def.displayName = name;
            Unit.ForcedNextId = id;
            UnitFactory.Create(def, faction, owner, pos, Quaternion.Euler(0f, yaw, 0f) * Vector3.forward);
        }

        static void ReadFortSpawn(BinaryReader r)
        {
            int id = r.ReadInt32();
            int owner = r.ReadInt32();
            string key = r.ReadString();
            Vector3 pos = NetCommands.ReadVector(r);
            float yaw = r.ReadSingle();
            if (Fortification.TryGet(id, out _)) return;
            FortificationDefinition def = FortificationCatalog.Get(key);
            if (def != null) Fortification.Create(def, owner, pos, yaw, id);
        }

        static void ReadDeath(BinaryReader r)
        {
            if (Unit.TryGet(r.ReadInt32(), out Unit u)) u.NetDie();
        }

        static void ReadShot(BinaryReader r)
        {
            int id = r.ReadInt32();
            Vector3 from = NetCommands.ReadVector(r);
            Vector3 to = NetCommands.ReadVector(r);
            if (Unit.TryGet(id, out Unit u) && u.Combat != null) u.Combat.ShowNetShot(from, to);
        }

        void ReadSnapshot(BinaryReader r)
        {
            for (int p = 0; p < 2; p++)
            {
                PlayerEconomy.Stock s = PlayerEconomy.Get(p);
                s.Supply = r.ReadSingle();
                s.Fuel = r.ReadSingle();
                s.SupplyIncome = r.ReadSingle();
                float domination = r.ReadSingle();
                BattleRules.ApplyNetState(BattleRules.WinnerId, BattleRules.Reason, p, domination);
            }
            int winner = r.ReadInt32();
            string reason = r.ReadString();
            BattleRules.ApplyNetState(winner, reason, 0, BattleRules.DominationSeconds(0));

            int points = r.ReadInt32();
            for (int i = 0; i < points; i++)
            {
                int owner = r.ReadInt32();
                int capturing = r.ReadInt32();
                float progress = r.ReadSingle();
                bool contested = r.ReadBoolean();
                if (i < CapturePoint.All.Count) CapturePoint.All[i].ApplyNetState(owner, capturing, progress, contested);
            }

            int units = r.ReadInt32();
            for (int i = 0; i < units; i++)
            {
                int id = r.ReadInt32();
                Vector3 pos = NetCommands.ReadVector(r);
                float yaw = r.ReadSingle();
                float health = r.ReadSingle();
                bool wounded = r.ReadBoolean();
                float suppression = r.ReadSingle();
                float construction = r.ReadSingle();
                var stance = (Stance)r.ReadByte();
                byte containerKind = r.ReadByte();
                int containerId = containerKind != NetProtocol.ContainerNone ? r.ReadInt32() : 0;

                if (!Unit.TryGet(id, out Unit u) || u.IsDead) continue;
                u.ApplyNetState(pos, yaw, health, wounded, suppression, construction, stance);
                SyncContainer(u, containerKind, containerId, pos);
            }

            int queues = r.ReadInt32();
            for (int i = 0; i < queues; i++)
            {
                int id = r.ReadInt32();
                int n = r.ReadInt32();
                keysBuffer.Clear();
                for (int k = 0; k < n; k++) keysBuffer.Add(r.ReadString());
                float progress = r.ReadSingle();
                bool hasRally = r.ReadBoolean();
                Vector3 rally = NetCommands.ReadVector(r);
                if (Unit.TryGet(id, out Unit s))
                {
                    var q = s.GetComponent<ProductionQueue>();
                    if (q != null) q.ApplyNetState(keysBuffer, progress, hasRally, rally);
                }
            }

            int forts = r.ReadInt32();
            for (int i = 0; i < forts; i++)
            {
                int id = r.ReadInt32();
                float progress = r.ReadSingle();
                if (Fortification.TryGet(id, out Fortification f)) f.SetProgress(progress);
            }

            global::LineOfFire.Abilities.GeneralAbilities.ReadState(r);
        }

        static void ReadAbilityFx(BinaryReader r)
        {
            int owner = r.ReadInt32();
            var type = (global::LineOfFire.Abilities.AbilityType)r.ReadByte();
            Vector3 pos = NetCommands.ReadVector(r);
            if ((int)type <= 2) global::LineOfFire.Abilities.GeneralAbilities.SpawnEffect(owner, type, pos, simulate: false);
        }

        /// <summary>Посадка в дом или машину и выход — по данным хоста.</summary>
        static void SyncContainer(Unit u, byte kind, int id, Vector3 position)
        {
            UnitContainer wanted = null;
            if (kind == NetProtocol.ContainerBuilding) UnitContainer.TryGet(id, out wanted);
            else if (kind == NetProtocol.ContainerVehicle && Unit.TryGet(id, out Unit vehicle)) wanted = vehicle.Transport;

            if (u.Container == wanted) return;
            if (u.Container != null) u.Container.Exit(u, position);
            if (wanted != null) wanted.TryEnter(u);
        }
    }
}
