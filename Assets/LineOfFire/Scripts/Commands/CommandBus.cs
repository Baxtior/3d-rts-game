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

        static void Execute(MoveCommand command)
        {
            var units = new List<Unit>(command.UnitIds.Length);
            foreach (int id in command.UnitIds)
            {
                // Чужими юнитами командовать нельзя — проверка здесь, а не в интерфейсе,
                // чтобы она работала и для приказов, пришедших по сети.
                if (Unit.TryGet(id, out Unit u) && u.OwnerId == command.PlayerId) units.Add(u);
            }
            if (units.Count == 0) return;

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

            for (int i = 0; i < units.Count; i++)
                units[i].MoveTo(slots[assignment[i]]);
        }
    }
}
