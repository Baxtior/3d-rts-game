using System.IO;
using LineOfFire.Commands;
using UnityEngine;

namespace LineOfFire.Network
{
    /// <summary>
    /// Упаковка приказов для отправки по сети. Клиент вместо выполнения приказа отправляет его хосту,
    /// хост выполняет его через тот же CommandBus. Номер игрока хост подставляет сам —
    /// так клиент не сможет командовать чужими юнитами.
    /// </summary>
    public static class NetCommands
    {
        enum Kind : byte
        {
            Move = 1,
            Attack = 2,
            Enter = 3,
            Unload = 4,
            Build = 5,
            Produce = 6,
            Cancel = 7,
            Rally = 8,
            Fortify = 9,
            Ability = 10
        }

        public static void Send(MoveCommand c) => Send(Kind.Move, w => { WriteIds(w, c.UnitIds); WriteVector(w, c.Target); });
        public static void Send(AttackCommand c) => Send(Kind.Attack, w => { WriteIds(w, c.UnitIds); w.Write(c.TargetId); w.Write(c.Ram); });
        public static void Send(EnterCommand c) => Send(Kind.Enter, w => { WriteIds(w, c.UnitIds); w.Write(c.ContainerId); });
        public static void Send(UnloadCommand c) => Send(Kind.Unload, w => WriteIds(w, c.UnitIds));
        public static void Send(BuildCommand c) => Send(Kind.Build, w => { w.Write(c.Key); WriteVector(w, c.Position); w.Write(c.Yaw); });
        public static void Send(ProduceCommand c) => Send(Kind.Produce, w => { w.Write(c.StructureId); w.Write(c.Key); });
        public static void Send(CancelProductionCommand c) => Send(Kind.Cancel, w => { w.Write(c.StructureId); w.Write(c.Index); });
        public static void Send(RallyCommand c) => Send(Kind.Rally, w => { WriteIds(w, c.StructureIds); WriteVector(w, c.Point); });

        public static void Send(AbilityCommand c) => Send(Kind.Ability, w => { w.Write((byte)c.Type); WriteVector(w, c.Position); });

        public static void Send(FortifyCommand c) => Send(Kind.Fortify, w =>
        {
            WriteIds(w, c.UnitIds);
            w.Write(c.Key);
            WriteVector(w, c.Position);
            w.Write(c.Yaw);
            w.Write(c.FortificationId);
        });

        static void Send(Kind kind, System.Action<BinaryWriter> body)
        {
            NetConnection conn = NetSession.Connection;
            if (conn == null) return;
            conn.Send(MessageType.Command, w =>
            {
                w.Write((byte)kind);
                body(w);
            });
        }

        /// <summary>Хост: выполнить приказ, пришедший от игрока playerId.</summary>
        public static void Execute(BinaryReader r, int playerId)
        {
            var kind = (Kind)r.ReadByte();
            switch (kind)
            {
                case Kind.Move:
                    CommandBus.Issue(new MoveCommand(playerId, ReadIds(r), ReadVector(r)));
                    break;
                case Kind.Attack:
                {
                    int[] ids = ReadIds(r);
                    int target = r.ReadInt32();
                    CommandBus.Issue(new AttackCommand(playerId, ids, target, r.ReadBoolean()));
                    break;
                }
                case Kind.Enter:
                    CommandBus.Issue(new EnterCommand(playerId, ReadIds(r), r.ReadInt32()));
                    break;
                case Kind.Unload:
                    CommandBus.Issue(new UnloadCommand(playerId, ReadIds(r)));
                    break;
                case Kind.Build:
                {
                    string key = r.ReadString();
                    Vector3 pos = ReadVector(r);
                    CommandBus.Issue(new BuildCommand(playerId, key, pos, r.ReadSingle()));
                    break;
                }
                case Kind.Produce:
                {
                    int id = r.ReadInt32();
                    CommandBus.Issue(new ProduceCommand(playerId, id, r.ReadString()));
                    break;
                }
                case Kind.Cancel:
                {
                    int id = r.ReadInt32();
                    CommandBus.Issue(new CancelProductionCommand(playerId, id, r.ReadInt32()));
                    break;
                }
                case Kind.Rally:
                    CommandBus.Issue(new RallyCommand(playerId, ReadIds(r), ReadVector(r)));
                    break;
                case Kind.Ability:
                {
                    var type = (global::LineOfFire.Abilities.AbilityType)r.ReadByte();
                    if ((int)type > 2) break;
                    CommandBus.Issue(new AbilityCommand(playerId, type, ReadVector(r)));
                    break;
                }
                case Kind.Fortify:
                {
                    int[] ids = ReadIds(r);
                    string key = r.ReadString();
                    Vector3 pos = ReadVector(r);
                    float yaw = r.ReadSingle();
                    CommandBus.Issue(new FortifyCommand(playerId, ids, key, pos, yaw, r.ReadInt32()));
                    break;
                }
                default:
                    Debug.LogWarning($"[Net] Неизвестный приказ {kind}");
                    break;
            }
        }

        static void WriteIds(BinaryWriter w, int[] ids)
        {
            w.Write(ids.Length);
            foreach (int id in ids) w.Write(id);
        }

        static int[] ReadIds(BinaryReader r)
        {
            int n = r.ReadInt32();
            if (n < 0 || n > 10000) throw new IOException("неверный список юнитов");
            var ids = new int[n];
            for (int i = 0; i < n; i++) ids[i] = r.ReadInt32();
            return ids;
        }

        public static void WriteVector(BinaryWriter w, Vector3 v)
        {
            w.Write(v.x);
            w.Write(v.y);
            w.Write(v.z);
        }

        public static Vector3 ReadVector(BinaryReader r) => new Vector3(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
    }
}
