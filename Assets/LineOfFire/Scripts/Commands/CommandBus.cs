using System.Collections.Generic;
using LineOfFire.Base;
using LineOfFire.Containers;
using LineOfFire.Economy;
using LineOfFire.Fortifications;
using LineOfFire.Network;
using LineOfFire.Units;
using UnityEngine;

namespace LineOfFire.Commands
{
    /// <summary>
    /// Приказ "двигаться". Содержит только данные (Id юнитов, точку, направление) —
    /// никаких ссылок на объекты Unity. Такой приказ можно сериализовать и отправить по сети.
    /// </summary>
    public readonly struct MoveCommand
    {
        public readonly int PlayerId;
        public readonly int[] UnitIds;
        public readonly Vector3 Target;

        public MoveCommand(int playerId, int[] unitIds, Vector3 target)
        {
            PlayerId = playerId;
            UnitIds = unitIds;
            Target = target;
        }
    }

    /// <summary>Приказ "атаковать цель": юниты сближаются, пока не смогут стрелять.</summary>
    public readonly struct AttackCommand
    {
        public readonly int PlayerId;
        public readonly int[] UnitIds;
        public readonly int TargetId;
        /// <summary>Технике: не стрелять с дистанции, а наехать на цель (давить пехоту).</summary>
        public readonly bool Ram;

        public AttackCommand(int playerId, int[] unitIds, int targetId, bool ram = false)
        {
            PlayerId = playerId;
            UnitIds = unitIds;
            TargetId = targetId;
            Ram = ram;
        }
    }

    /// <summary>Приказ занять здание или сесть в машину (по Id контейнера).</summary>
    public readonly struct EnterCommand
    {
        public readonly int PlayerId;
        public readonly int[] UnitIds;
        public readonly int ContainerId;

        public EnterCommand(int playerId, int[] unitIds, int containerId)
        {
            PlayerId = playerId;
            UnitIds = unitIds;
            ContainerId = containerId;
        }
    }

    /// <summary>Приказ высадить десант из машин и вывести бойцов из зданий.</summary>
    public readonly struct UnloadCommand
    {
        public readonly int PlayerId;
        public readonly int[] UnitIds;

        public UnloadCommand(int playerId, int[] unitIds)
        {
            PlayerId = playerId;
            UnitIds = unitIds;
        }
    }

    /// <summary>Заложить постройку: key из каталога, точка и поворот (градусы вокруг Y).</summary>
    public readonly struct BuildCommand
    {
        public readonly int PlayerId;
        public readonly string Key;
        public readonly Vector3 Position;
        public readonly float Yaw;

        public BuildCommand(int playerId, string key, Vector3 position, float yaw)
        {
            PlayerId = playerId;
            Key = key;
            Position = position;
            Yaw = yaw;
        }
    }

    /// <summary>
    /// Рыть окоп. FortificationId = 0 — заложить новый (Key, Position, Yaw),
    /// иначе — помочь рыть уже заложенный свой окоп.
    /// </summary>
    public readonly struct FortifyCommand
    {
        public readonly int PlayerId;
        public readonly int[] UnitIds;
        public readonly string Key;
        public readonly Vector3 Position;
        public readonly float Yaw;
        public readonly int FortificationId;

        public FortifyCommand(int playerId, int[] unitIds, string key, Vector3 position, float yaw, int fortificationId = 0)
        {
            PlayerId = playerId;
            UnitIds = unitIds;
            Key = key ?? "";
            Position = position;
            Yaw = yaw;
            FortificationId = fortificationId;
        }
    }

    /// <summary>Применить способность генерала в точке.</summary>
    public readonly struct AbilityCommand
    {
        public readonly int PlayerId;
        public readonly global::LineOfFire.Abilities.AbilityType Type;
        public readonly Vector3 Position;

        public AbilityCommand(int playerId, global::LineOfFire.Abilities.AbilityType type, Vector3 position)
        {
            PlayerId = playerId;
            Type = type;
            Position = position;
        }
    }

    /// <summary>Поставить юнита в очередь найма постройки.</summary>
    public readonly struct ProduceCommand
    {
        public readonly int PlayerId;
        public readonly int StructureId;
        public readonly string Key;

        public ProduceCommand(int playerId, int structureId, string key)
        {
            PlayerId = playerId;
            StructureId = structureId;
            Key = key;
        }
    }

    /// <summary>Убрать юнита из очереди найма (деньги возвращаются).</summary>
    public readonly struct CancelProductionCommand
    {
        public readonly int PlayerId;
        public readonly int StructureId;
        public readonly int Index;

        public CancelProductionCommand(int playerId, int structureId, int index)
        {
            PlayerId = playerId;
            StructureId = structureId;
            Index = index;
        }
    }

    /// <summary>Точка сбора для новых юнитов из построек.</summary>
    public readonly struct RallyCommand
    {
        public readonly int PlayerId;
        public readonly int[] StructureIds;
        public readonly Vector3 Point;

        public RallyCommand(int playerId, int[] structureIds, Vector3 point)
        {
            PlayerId = playerId;
            StructureIds = structureIds;
            Point = point;
        }
    }

    /// <summary>
    /// Все приказы игрока и ИИ проходят через эту шину.
    /// В одиночной игре и на хосте приказ выполняется сразу.
    /// На клиенте сетевой игры приказ отправляется хосту (NetCommands), а выполняет его хост.
    /// </summary>
    public static class CommandBus
    {
        public const float DefaultSpacing = 2.2f;

        public static void Issue(MoveCommand command)
        {
            if (NetSession.IsClient) NetCommands.Send(command);
            else Execute(command);
        }

        public static void Issue(AttackCommand command)
        {
            if (NetSession.IsClient) NetCommands.Send(command);
            else Execute(command);
        }

        public static void Issue(EnterCommand command)
        {
            if (NetSession.IsClient) NetCommands.Send(command);
            else Execute(command);
        }

        public static void Issue(UnloadCommand command)
        {
            if (NetSession.IsClient) NetCommands.Send(command);
            else Execute(command);
        }

        /// <summary>На клиенте возвращает true сразу: проверит и выполнит хост.</summary>
        public static bool Issue(BuildCommand command)
        {
            if (!NetSession.IsClient) return Execute(command);
            NetCommands.Send(command);
            return true;
        }

        public static bool Issue(ProduceCommand command)
        {
            if (!NetSession.IsClient) return Execute(command);
            NetCommands.Send(command);
            return true;
        }

        public static void Issue(CancelProductionCommand command)
        {
            if (NetSession.IsClient) NetCommands.Send(command);
            else Execute(command);
        }

        public static void Issue(RallyCommand command)
        {
            if (NetSession.IsClient) NetCommands.Send(command);
            else Execute(command);
        }

        static bool Execute(BuildCommand command)
        {
            UnitDefinition def = UnitCatalog.ForPlayer(command.PlayerId, command.Key);
            if (def == null || !def.isStructure) return false;
            if (!BuildPlacement.IsValid(command.PlayerId, def, command.Position, command.Yaw)) return false;
            if (!PlayerEconomy.TrySpend(command.PlayerId, def)) return false;
            Unit hq = StructureUtil.FindHeadquarters(command.PlayerId);
            Faction faction = hq != null ? hq.Faction : PlayerEconomy.Get(command.PlayerId).Faction;
            Vector3 facing = Quaternion.Euler(0f, command.Yaw, 0f) * Vector3.forward;
            UnitFactory.Create(def, faction, command.PlayerId, command.Position, facing, underConstruction: true);
            return true;
        }

        /// <summary>На клиенте возвращает true сразу: проверит и выполнит хост.</summary>
        public static bool Issue(AbilityCommand command)
        {
            if (!NetSession.IsClient)
                return global::LineOfFire.Abilities.GeneralAbilities.TryActivate(command.PlayerId, command.Type, command.Position);
            NetCommands.Send(command);
            return true;
        }

        public static bool Issue(FortifyCommand command)
        {
            if (!NetSession.IsClient) return Execute(command);
            NetCommands.Send(command);
            return true;
        }

        static bool Execute(FortifyCommand command)
        {
            var engineers = ResolveOwnUnits(command.PlayerId, command.UnitIds);
            engineers.RemoveAll(u => !u.Definition.isEngineer || u.Brain == null);
            if (engineers.Count == 0) return false;

            Fortification target;
            if (command.FortificationId > 0)
            {
                if (!Fortification.TryGet(command.FortificationId, out target)) return false;
                if (target.OwnerId != command.PlayerId || target.IsComplete) return false;
            }
            else
            {
                FortificationDefinition def = FortificationCatalog.Get(command.Key);
                if (def == null || !Fortification.IsValid(def, command.Position, command.Yaw)) return false;
                if (!PlayerEconomy.TrySpendSupply(command.PlayerId, def.costSupply)) return false;
                target = Fortification.Create(def, command.PlayerId, command.Position, command.Yaw);
            }

            foreach (Unit u in engineers) u.Brain.OnDigOrder(target);
            return true;
        }

        static bool TryGetOwnStructure(int playerId, int id, out ProductionQueue queue)
        {
            queue = null;
            if (!Unit.TryGet(id, out Unit u) || !u.IsAlive || u.OwnerId != playerId) return false;
            queue = u.GetComponent<ProductionQueue>();
            return queue != null;
        }

        static bool Execute(ProduceCommand command) =>
            TryGetOwnStructure(command.PlayerId, command.StructureId, out var q) && q.TryEnqueue(command.Key);

        static void Execute(CancelProductionCommand command)
        {
            if (TryGetOwnStructure(command.PlayerId, command.StructureId, out var q)) q.Cancel(command.Index);
        }

        static void Execute(RallyCommand command)
        {
            foreach (int id in command.StructureIds)
                if (TryGetOwnStructure(command.PlayerId, id, out var q)) q.SetRallyPoint(command.Point);
        }

        static void Execute(EnterCommand command)
        {
            if (!UnitContainer.TryGet(command.ContainerId, out UnitContainer target)) return;
            // В чужую машину сесть нельзя, в занятое врагом здание — тоже (проверит CanEnter).
            if (target is VehicleTransport t && t.OwnerId != command.PlayerId) return;
            foreach (var u in ResolveOwnUnits(command.PlayerId, command.UnitIds))
            {
                if (!u.IsInfantry) continue;
                u.Brain.OnEnterOrder(target);
            }
        }

        static void Execute(UnloadCommand command)
        {
            foreach (var u in ResolveOwnUnits(command.PlayerId, command.UnitIds))
            {
                if (u.Transport != null) u.Transport.Unload();
                else if (u.IsInside) u.Container.Exit(u, u.transform.position);
            }
        }

        /// <summary>
        /// Свои живые юниты из списка Id. Чужими юнитами командовать нельзя — проверка здесь,
        /// а не в интерфейсе, чтобы она работала и для приказов, пришедших по сети.
        /// </summary>
        static List<Unit> ResolveOwnUnits(int playerId, int[] ids)
        {
            var units = new List<Unit>(ids.Length);
            foreach (int id in ids)
                if (Unit.TryGet(id, out Unit u) && u.IsAlive && u.OwnerId == playerId) units.Add(u);
            return units;
        }

        static void Execute(AttackCommand command)
        {
            if (!Unit.TryGet(command.TargetId, out Unit target) || !target.IsAlive) return;
            if (target.OwnerId == command.PlayerId) return;
            var attackers = ResolveOwnUnits(command.PlayerId, command.UnitIds);
            Squad.Form(attackers);
            foreach (var u in attackers)
            {
                if (u.IsStructure || u.Brain == null) continue;
                u.Brain.OnAttackOrder();
                if (command.Ram && u.Definition.isVehicle && target.IsInfantry) u.Combat.OrderRam(target);
                else u.Combat.OrderAttack(target);
            }
        }

        static void Execute(MoveCommand command)
        {
            var units = ResolveOwnUnits(command.PlayerId, command.UnitIds);
            units.RemoveAll(u => u.IsStructure || u.Brain == null);
            if (units.Count == 0) return;
            // Приказ двигаться отменяет приказ атаки. Огонь по целям в пути юниты ведут сами.
            foreach (var u in units) u.Combat.ClearOrders();
            // Пехота, получившая общий приказ, — одно отделение.
            Squad.Form(units);

            // Строй смотрит от центра группы в сторону цели.
            Vector3 centroid = Vector3.zero;
            foreach (var u in units) centroid += u.transform.position;
            centroid /= units.Count;
            Vector3 facing = command.Target - centroid;

            // Расстояние между юнитами зависит от их размера (у машин больше).
            float maxRadius = 0f;
            foreach (var u in units) maxRadius = Mathf.Max(maxRadius, u.Agent.radius);
            float spacing = Mathf.Max(DefaultSpacing, maxRadius * 2.5f);

            List<Vector3> slots = Formation.Box(command.Target, facing, units.Count, spacing);
            var positions = new List<Vector3>(units.Count);
            foreach (var u in units) positions.Add(u.transform.position);
            int[] assignment = Formation.AssignSlots(positions, slots);

            // По прибытии бойцы сами разойдутся по ближайшим укрытиям (UnitBrain).
            for (int i = 0; i < units.Count; i++)
                units[i].Brain.OnMoveOrder(slots[assignment[i]], facing);
        }
    }
}
