using System.Collections.Generic;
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

        public AttackCommand(int playerId, int[] unitIds, int targetId)
        {
            PlayerId = playerId;
            UnitIds = unitIds;
            TargetId = targetId;
        }
    }

    /// <summary>
    /// Все приказы игрока и ИИ проходят через эту шину.
    /// Сейчас приказ выполняется сразу. Для игры по локальной сети (недели 12–13)
    /// здесь появится очередь: приказы будут собираться по тикам симуляции
    /// и выполняться одинаково на обоих компьютерах.
    /// </summary>
    public static class CommandBus
    {
        public const float DefaultSpacing = 2.2f;

        public static void Issue(MoveCommand command) => Execute(command);

        public static void Issue(AttackCommand command) => Execute(command);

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
            foreach (var u in ResolveOwnUnits(command.PlayerId, command.UnitIds))
            {
                u.Brain.OnAttackOrder();
                u.Combat.OrderAttack(target);
            }
        }

        static void Execute(MoveCommand command)
        {
            var units = ResolveOwnUnits(command.PlayerId, command.UnitIds);
            if (units.Count == 0) return;
            // Приказ двигаться отменяет приказ атаки. Огонь по целям в пути юниты ведут сами.
            foreach (var u in units) u.Combat.ClearOrders();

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
