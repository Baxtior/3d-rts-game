using System.Collections.Generic;
using UnityEngine;

namespace LineOfFire.Units
{
    /// <summary>
    /// Отделение: пехотинцы, получившие один приказ. Делится на две огневые группы (через одного).
    /// - Перебежки по очереди: пока одна группа бежит, другая лежит в укрытии и прикрывает огнём.
    /// - Прикрывающие прижимают врага сильнее (огонь на подавление).
    /// - Общая цель: бойцы охотнее стреляют туда же, куда стреляют товарищи.
    /// - Дистанция: бойцы не занимают укрытия вплотную друг к другу.
    /// </summary>
    public class Squad
    {
        static readonly Dictionary<int, Squad> byUnit = new Dictionary<int, Squad>();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics() => byUnit.Clear();

        readonly List<Unit> members = new List<Unit>();

        /// <summary>Цель, по которой отделение стреляло последней.</summary>
        public Unit FocusTarget { get; private set; }
        float focusTime;

        public IReadOnlyList<Unit> Members => members;

        public static Squad Of(Unit unit) =>
            unit != null && byUnit.TryGetValue(unit.Id, out Squad s) ? s : null;

        /// <summary>Собрать отделение из пехоты, получившей общий приказ. Одиночка в отделение не входит.</summary>
        public static void Form(IEnumerable<Unit> units)
        {
            var infantry = new List<Unit>();
            foreach (Unit u in units)
                if (u != null && u.IsInfantry) infantry.Add(u);

            foreach (Unit u in infantry) Leave(u);
            if (infantry.Count < 2) return;

            var squad = new Squad();
            foreach (Unit u in infantry)
            {
                squad.members.Add(u);
                byUnit[u.Id] = squad;
            }
        }

        static void Leave(Unit u)
        {
            if (!byUnit.TryGetValue(u.Id, out Squad old)) return;
            old.members.Remove(u);
            byUnit.Remove(u.Id);
        }

        /// <summary>Огневая группа бойца: 0 или 1 (через одного по порядку в отделении).</summary>
        public int TeamOf(Unit u) => members.IndexOf(u) % 2;

        static bool Active(Unit m) => m != null && m.IsAlive && m.Brain != null;

        /// <summary>Кто-то из другой огневой группы сейчас перебегает — ждём, прикрываем.</summary>
        public bool OtherTeamBounding(Unit self)
        {
            int team = TeamOf(self);
            foreach (Unit m in members)
                if (m != self && Active(m) && TeamOf(m) != team && m.Brain.IsBounding) return true;
            return false;
        }

        /// <summary>Кто-то из отделения (кроме self) перебегает.</summary>
        public bool AnyBounding(Unit self)
        {
            foreach (Unit m in members)
                if (m != self && Active(m) && m.Brain.IsBounding) return true;
            return false;
        }

        /// <summary>Укрытие товарища по отделению ближе radius к точке (чтобы не сбиваться в кучу).</summary>
        public bool IsNearMemberCover(Vector3 point, Unit self, float radius)
        {
            float r2 = radius * radius;
            foreach (Unit m in members)
            {
                if (m == self || !Active(m) || m.Brain.Cover == null) continue;
                Vector3 d = m.Brain.Cover.Position - point;
                if (d.x * d.x + d.z * d.z < r2) return true;
            }
            return false;
        }

        public void ReportTarget(Unit target)
        {
            FocusTarget = target;
            focusTime = Time.time;
        }

        /// <summary>Общая цель ещё актуальна (по ней стреляли последние 5 с).</summary>
        public Unit CurrentFocus =>
            FocusTarget != null && FocusTarget.IsTargetable && Time.time - focusTime < 5f ? FocusTarget : null;
    }
}
