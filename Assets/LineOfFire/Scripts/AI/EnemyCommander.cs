using System.Collections.Generic;
using LineOfFire.Base;
using LineOfFire.Commands;
using LineOfFire.Economy;
using LineOfFire.Units;
using LineOfFire.Visibility;
using UnityEngine;

namespace LineOfFire.AI
{
    public enum AiDifficulty
    {
        Easy,
        Normal,
        Hard
    }

    /// <summary>
    /// ИИ противника — "командир". Раз в несколько секунд оценивает обстановку и отдаёт приказы.
    ///
    /// Важно: командир играет по тем же правилам, что и человек. Он не двигает юнитов напрямую,
    /// а отдаёт те же приказы через CommandBus, тратит те же ресурсы и видит только то,
    /// что видят его юниты (кроме расположения штаба игрока — его он знает с начала боя).
    ///
    /// Что он делает:
    /// 1. Экономика: грузовик, казарма, завод, постоянный найм пехоты и техники.
    /// 2. Захват: отряды идут на ничьи и чужие точки снабжения.
    /// 3. Оборона: если игрок подошёл к базе, все свободные войска атакуют его.
    /// 4. Атака волнами: набрав достаточно войск, отряд идёт на точки, а затем на базу игрока.
    /// 5. Отход: отряд, потерявший большую часть бойцов, отходит к базе и пополняется.
    /// </summary>
    public class EnemyCommander : MonoBehaviour
    {
        /// <summary>
        /// Скрытая стратегия (правило №2: покер, а не шахматы). Игрок её не видит и должен
        /// разведать: пропустил раш — потерял армию на второй минуте.
        /// </summary>
        public enum Strategy
        {
            Rush,   // всё стартовое войско — сразу на базу, только пехота, завод поздно
            Tech,   // ранний завод, много техники, первая волна позже, но тяжёлая
            Turtle  // держит ближние точки большими отрядами, бьёт артиллерией, волны поздно
        }

        enum Task
        {
            Capture,
            Attack,
            Defend,
            Retreat
        }

        class Squad
        {
            public readonly List<int> Ids = new List<int>();
            public Task Task;
            public CapturePoint Point;
            public Unit TargetStructure;
            public Unit DefendTarget;
            public int StartSize;
            public float LastOrderTime = -100f;
            public bool AttackOrdered;
        }

        struct Settings
        {
            public float ThinkInterval;
            public float FirstWaveDelay;
            public int FirstWaveSize;
            public int MaxWaveSize;
            public float RetreatFraction;
            public float IncomeBonus;
            public int Trucks;
            /// <summary>Сколько ждать, прежде чем отстраивать разрушенное здание, с.</summary>
            public float RebuildDelay;
            /// <summary>Предел армии (без грузовиков): больше не нанимает.</summary>
            public int ArmyCap;
        }

        // Порядок найма пехоты: в основном стрелки, плюс пулемёты, гранатомёты и медики.
        static readonly string[] InfantryCycle =
            { "rifleman", "rifleman", "mg", "rifleman", "at", "medic", "rifleman", "mg", "rifleman", "at" };

        const float DefenseRadius = 70f;
        const float ReorderInterval = 12f;
        int CaptureSquadSize => strategy == Strategy.Turtle ? 5 : 3;

        [SerializeField] AiDifficulty difficulty = AiDifficulty.Normal;

        int playerId;
        int opponentId;
        Settings settings;
        float thinkTimer;
        float elapsed;
        bool initialized;
        int cycleIndex;
        int waveSize;
        int wavesSent;
        Strategy strategy;
        float factoryDelay = 120f;
        int maxVehicles = 3;

        /// <summary>Стратегию знает только сам ИИ (для отладки и экрана итогов).</summary>
        public Strategy CurrentStrategy => strategy;

        readonly HashSet<int> known = new HashSet<int>();
        readonly List<int> pool = new List<int>();
        readonly List<Squad> squads = new List<Squad>();
        readonly HashSet<int> rallySet = new HashSet<int>();
        // Когда здание этого типа было потеряно (по ключу). Отстраиваем не сразу.
        readonly Dictionary<string, float> lostAt = new Dictionary<string, float>();
        readonly Dictionary<string, bool> hadStructure = new Dictionary<string, bool>();
        bool baseUnderAttack;

        public AiDifficulty Difficulty => difficulty;

        /// <summary>Строка для интерфейса: что сейчас делает ИИ.</summary>
        public string Status { get; private set; } = "";

        public void Init(int aiPlayerId, int humanPlayerId, AiDifficulty level)
        {
            playerId = aiPlayerId;
            opponentId = humanPlayerId;
            difficulty = level;
            settings = MakeSettings(level);
            ChooseStrategy(first: true);
            waveSize = settings.FirstWaveSize;
            thinkTimer = settings.ThinkInterval;
        }

        /// <summary>
        /// Тайно выбирает стратегию. «Монолит» охотнее рашит массой, «Эгида» охотнее уходит в технику.
        /// После каждой волны может сменить её — нельзя один раз разведать и расслабиться.
        /// </summary>
        void ChooseStrategy(bool first)
        {
            bool monolith = FactionRoster.Of(playerId) != Faction.Aegis;
            float rush = monolith ? 0.45f : 0.3f;
            float tech = monolith ? 0.25f : 0.4f;
            if (difficulty == AiDifficulty.Easy) rush *= 0.5f;
            if (!first) rush *= 0.6f; // поздний «раш» — это просто частые волны
            float roll = Random.value * (rush + tech + 0.3f);
            strategy = roll < rush ? Strategy.Rush : roll < rush + tech ? Strategy.Tech : Strategy.Turtle;

            Settings basis = MakeSettings(difficulty);
            switch (strategy)
            {
                case Strategy.Rush:
                    // Стартовое войско уходит почти сразу: на нормальной сложности — на второй минуте.
                    if (first)
                        settings.FirstWaveDelay = difficulty == AiDifficulty.Hard ? 60f : difficulty == AiDifficulty.Easy ? 150f : 90f;
                    settings.FirstWaveSize = Mathf.Max(4, basis.FirstWaveSize - 1);
                    factoryDelay = 240f;
                    maxVehicles = 1;
                    break;
                case Strategy.Tech:
                    if (first) settings.FirstWaveDelay = basis.FirstWaveDelay * 1.3f;
                    settings.FirstWaveSize = basis.FirstWaveSize + 3;
                    factoryDelay = 45f;
                    maxVehicles = 5;
                    break;
                default:
                    if (first) settings.FirstWaveDelay = basis.FirstWaveDelay * 1.8f;
                    settings.FirstWaveSize = basis.FirstWaveSize + 2;
                    factoryDelay = 120f;
                    maxVehicles = 3;
                    break;
            }
        }

        static Settings MakeSettings(AiDifficulty level)
        {
            switch (level)
            {
                case AiDifficulty.Easy:
                    return new Settings
                    {
                        ThinkInterval = 4f, FirstWaveDelay = 300f, FirstWaveSize = 4, MaxWaveSize = 8,
                        RetreatFraction = 0.5f, IncomeBonus = 0f, Trucks = 1, RebuildDelay = 150f, ArmyCap = 18
                    };
                case AiDifficulty.Hard:
                    return new Settings
                    {
                        ThinkInterval = 2f, FirstWaveDelay = 120f, FirstWaveSize = 7, MaxWaveSize = 14,
                        RetreatFraction = 0.3f, IncomeBonus = 0.3f, Trucks = 2, RebuildDelay = 60f, ArmyCap = 40
                    };
                default:
                    return new Settings
                    {
                        ThinkInterval = 3f, FirstWaveDelay = 200f, FirstWaveSize = 5, MaxWaveSize = 11,
                        RetreatFraction = 0.4f, IncomeBonus = 0f, Trucks = 1, RebuildDelay = 90f, ArmyCap = 28
                    };
            }
        }

        void Update()
        {
            if (!global::LineOfFire.Network.NetSession.IsSimulating) return;
            if (settings.ThinkInterval <= 0f) return; // Init не вызван
            elapsed += Time.deltaTime;
            thinkTimer -= Time.deltaTime;
            if (thinkTimer > 0f) return;
            thinkTimer = settings.ThinkInterval;
            if (BattleRules.IsOver) return;
            Think();
            TryArtillery();
        }

        void Think()
        {
            Unit hq = StructureUtil.FindHeadquarters(playerId);
            RefreshUnits();
            if (hq == null)
            {
                Status = "штаб потерян";
                return;
            }

            ApplyIncomeBonus();
            baseUnderAttack = FindThreat(hq) != null;
            ManageEconomy(hq);

            if (TryDefend(hq)) return;

            UpdateSquads(hq);
            FormSquads(hq);
        }

        // ---------- Учёт юнитов ----------

        void RefreshUnits()
        {
            // Раненых из резерва не выкидываем: медик может их поднять.
            pool.RemoveAll(IsGone);
            foreach (Squad s in squads) s.Ids.RemoveAll(id => !Unit.TryGet(id, out Unit u) || u.IsDead);

            foreach (Unit u in Unit.All)
            {
                if (u.OwnerId != playerId || u.IsStructure || u.IsDead || known.Contains(u.Id)) continue;
                known.Add(u.Id);
                // Грузовики работают сами.
                if (u.Definition.isTruck) continue;
                // Стартовый отряд тоже идёт в дело: на симметричной карте обороняемых позиций нет.
                pool.Add(u.Id);
            }
            initialized = true;
        }

        static bool IsUsable(int id) => Unit.TryGet(id, out Unit u) && u.IsAlive;

        static bool IsGone(int id) => !Unit.TryGet(id, out Unit u) || u.IsDead;

        static int CountAlive(List<int> ids)
        {
            int n = 0;
            foreach (int id in ids)
                if (IsUsable(id)) n++;
            return n;
        }

        static Vector3 Centroid(List<int> ids)
        {
            Vector3 sum = Vector3.zero;
            int n = 0;
            foreach (int id in ids)
            {
                if (!Unit.TryGet(id, out Unit u) || !u.IsAlive) continue;
                sum += u.transform.position;
                n++;
            }
            return n > 0 ? sum / n : Vector3.zero;
        }

        int[] AliveIds(List<int> ids)
        {
            var result = new List<int>(ids.Count);
            foreach (int id in ids)
                if (IsUsable(id)) result.Add(id);
            return result.ToArray();
        }

        // ---------- Экономика ----------

        void ApplyIncomeBonus()
        {
            if (settings.IncomeBonus <= 0f) return;
            PlayerEconomy.Stock s = PlayerEconomy.Get(playerId);
            PlayerEconomy.AddSupply(playerId, s.SupplyIncome * settings.IncomeBonus * settings.ThinkInterval);
        }

        void ManageEconomy(Unit hq)
        {
            PlayerEconomy.Stock stock = PlayerEconomy.Get(playerId);

            Unit barracks = TrackStructure("barracks");
            Unit factory = TrackStructure("factory");

            // 1. Грузовики за топливом.
            if (CountOwn(u => u.Definition.isTruck) + QueuedCount(hq, "truck") < settings.Trucks)
                CommandBus.Issue(new ProduceCommand(playerId, hq.Id, "truck"));

            // 2. Казарма — в первую очередь.
            if (barracks == null)
            {
                if (CanBuildNow("barracks") && stock.Supply >= UnitCatalog.ForPlayer(playerId, "barracks").costSupply)
                    TryBuild(hq, "barracks");
                return;
            }

            // 3. Завод — когда казарма готова и бой идёт пару минут.
            if (factory == null && barracks.IsConstructed && elapsed > factoryDelay && CanBuildNow("factory") &&
                stock.Supply >= UnitCatalog.ForPlayer(playerId, "factory").costSupply + 100)
                TryBuild(hq, "factory");

            SetRally(hq, barracks);
            if (factory != null) SetRally(hq, factory);

            // 4. Техника: до трёх машин, из них один танк, если хватает топлива и запас снабжения.
            if (factory != null && factory.IsConstructed)
            {
                var fq = factory.GetComponent<ProductionQueue>();
                int vehicles = CountOwn(u => u.Definition.isVehicle && !u.Definition.isTruck);
                Faction faction = FactionRoster.Of(playerId);
                string key;
                if (FactionRoster.Has(faction, "tank"))
                    key = CountOwn(u => u.Definition.key == "tank") == 0 ? "tank" : "apc";
                else // «Эгида»: танков нет — БТР и станция РЭБ против чужих дронов
                    key = CountOwn(u => u.Definition.key == "ew") == 0 && vehicles >= 1 ? "ew" : "apc";
                UnitDefinition vehicle = UnitCatalog.ForPlayer(playerId, key);
                if (fq != null && fq.Queue.Count == 0 && vehicles < maxVehicles && ArmySize() < settings.ArmyCap &&
                    stock.Fuel >= vehicle.costFuel && stock.Supply >= vehicle.costSupply + 120)
                    CommandBus.Issue(new ProduceCommand(playerId, factory.Id, key));
            }

            // 5. Пехота: держим в казарме очередь из двух.
            if (barracks.IsConstructed)
            {
                var bq = barracks.GetComponent<ProductionQueue>();
                if (bq != null && bq.Queue.Count < 2 && ArmySize() + bq.Queue.Count < settings.ArmyCap)
                {
                    // Увидели вражескую технику — добавляем пару FPV-дронов: они сами найдут её и взорвут.
                    bool hasFpv = FactionRoster.Has(FactionRoster.Of(playerId), "fpv");
                    if (hasFpv && EnemyArmorSpotted() && CountOwn(u => u.Definition.key == "fpv") + QueuedCount(barracks, "fpv") < 2)
                    {
                        CommandBus.Issue(new ProduceCommand(playerId, barracks.Id, "fpv"));
                    }
                    else
                    {
                        string key = InfantryCycle[cycleIndex % InfantryCycle.Length];
                        if (CommandBus.Issue(new ProduceCommand(playerId, barracks.Id, key))) cycleIndex++;
                    }
                }
            }
        }

        /// <summary>
        /// Артудар ИИ: по скоплению хотя бы из 4 видимых врагов, если рядом нет своих.
        /// Целится в бойца, вокруг которого больше всего его товарищей.
        /// </summary>
        void TryArtillery()
        {
            // У каждой фракции свой удар: «Монолит» — артудар (или огневой вал), «Эгида» — высокоточный.
            var type = global::LineOfFire.Abilities.AbilityType.Artillery;
            if (global::LineOfFire.Abilities.GeneralAbilities.CanUse(playerId, global::LineOfFire.Abilities.AbilityType.Barrage))
                type = global::LineOfFire.Abilities.AbilityType.Barrage;
            else if (!global::LineOfFire.Abilities.GeneralAbilities.CanUse(playerId, type))
                type = global::LineOfFire.Abilities.AbilityType.Precision;
            if (!global::LineOfFire.Abilities.GeneralAbilities.CanUse(playerId, type)) return;
            float radius = global::LineOfFire.Abilities.AbilityCatalog.Get(type).radius;
            float r2 = radius * radius;

            var visible = new List<Unit>();
            foreach (Unit u in Unit.All)
                if (u.OwnerId != playerId && u.IsTargetable && !u.IsDrone && !u.IsStructure &&
                    VisibilitySystem.IsVisibleTo(playerId, u))
                    visible.Add(u);

            Unit best = null;
            int bestCount = type == global::LineOfFire.Abilities.AbilityType.Barrage ? 6 : 3;
            if (type == global::LineOfFire.Abilities.AbilityType.Precision)
            {
                // Высокоточный удар — по технике: две ракеты в крышу.
                best = visible.Find(u => u.Definition.isVehicle);
                visible.Clear();
            }
            foreach (Unit c in visible)
            {
                int n = 0;
                foreach (Unit o in visible)
                {
                    Vector3 d = o.transform.position - c.transform.position;
                    if (d.x * d.x + d.z * d.z <= r2 * 0.5f) n++;
                }
                if (n > bestCount)
                {
                    best = c;
                    bestCount = n;
                }
            }
            if (best == null) return;

            // Своих под снаряды не подставляем.
            Vector3 target = best.transform.position;
            float safe = radius + 6f;
            foreach (Unit u in Unit.All)
            {
                if (u.OwnerId != playerId || u.IsDead || u.IsDrone) continue;
                Vector3 d = u.transform.position - target;
                if (d.x * d.x + d.z * d.z <= safe * safe) return;
            }
            CommandBus.Issue(new AbilityCommand(playerId, type, target));
        }

        /// <summary>ИИ видит хотя бы одну бронированную машину противника (честно, через туман войны).</summary>
        bool EnemyArmorSpotted()
        {
            foreach (Unit u in Unit.All)
            {
                if (u.OwnerId == playerId || !u.IsAlive || !u.Definition.isVehicle || !u.IsArmored) continue;
                if (global::LineOfFire.Visibility.VisibilitySystem.IsVisibleTo(playerId, u)) return true;
            }
            return false;
        }

        /// <summary>Находит своё здание и запоминает момент, когда оно было разрушено.</summary>
        Unit TrackStructure(string key)
        {
            Unit u = FindOwnStructure(key);
            hadStructure.TryGetValue(key, out bool had);
            if (u == null && had) lostAt[key] = elapsed;
            hadStructure[key] = u != null;
            return u;
        }

        /// <summary>
        /// Строить можно, если база не под атакой и после потери такого здания прошла пауза.
        /// Иначе разрушенная казарма тут же вырастала бы снова.
        /// </summary>
        bool CanBuildNow(string key)
        {
            if (baseUnderAttack) return false;
            return !lostAt.TryGetValue(key, out float t) || elapsed - t >= settings.RebuildDelay;
        }

        int ArmySize() => CountOwn(u => !u.IsStructure && !u.Definition.isTruck);

        Unit FindOwnStructure(string key)
        {
            foreach (Unit u in Unit.All)
                if (u.OwnerId == playerId && u.IsAlive && u.IsStructure && u.Definition.key == key) return u;
            return null;
        }

        int CountOwn(System.Predicate<Unit> match)
        {
            int n = 0;
            foreach (Unit u in Unit.All)
                if (u.OwnerId == playerId && u.IsAlive && match(u)) n++;
            return n;
        }

        static int QueuedCount(Unit structure, string key)
        {
            var q = structure.GetComponent<ProductionQueue>();
            if (q == null) return 0;
            int n = 0;
            foreach (string k in q.Queue)
                if (k == key) n++;
            return n;
        }

        /// <summary>Точка сбора — перед штабом, в сторону центра карты.</summary>
        Vector3 RallyPoint(Unit hq)
        {
            Vector3 toCenter = -hq.transform.position;
            toCenter.y = 0f;
            if (toCenter.sqrMagnitude < 1f) toCenter = Vector3.forward;
            return hq.transform.position + toCenter.normalized * 35f;
        }

        void SetRally(Unit hq, Unit structure)
        {
            if (rallySet.Contains(structure.Id)) return;
            CommandBus.Issue(new RallyCommand(playerId, new[] { structure.Id }, RallyPoint(hq)));
            rallySet.Add(structure.Id);
        }

        /// <summary>Ищет свободное место вокруг штаба: кольцами от 25 до 65 м, сначала в сторону своего тыла.</summary>
        bool TryBuild(Unit hq, string key)
        {
            UnitDefinition def = UnitCatalog.ForPlayer(playerId, key);
            // Казарма и завод — на своём месте в базе штаба.
            if (BaseSlots.HasSlot(key))
                return BaseSlots.TryGet(hq.transform.position, key, out BaseSlots.Slot slot) &&
                       CommandBus.Issue(new BuildCommand(playerId, key, slot.position, slot.yaw));
            Vector3 center = hq.transform.position;
            Vector3 back = center;
            back.y = 0f;
            float baseAngle = Mathf.Atan2(back.x, back.z) * Mathf.Rad2Deg; // направление от центра карты

            for (float radius = 25f; radius <= 65f; radius += 10f)
            {
                for (int i = 0; i < 12; i++)
                {
                    // 0, +30, -30, +60, -60 ... — сначала позиции ближе к тылу.
                    float offset = ((i + 1) / 2) * 30f * (i % 2 == 0 ? 1f : -1f);
                    float angle = (baseAngle + 90f + offset) * Mathf.Deg2Rad;
                    Vector3 pos = center + new Vector3(Mathf.Sin(angle), 0f, Mathf.Cos(angle)) * radius;
                    pos.x = Mathf.Round(pos.x);
                    pos.z = Mathf.Round(pos.z);
                    pos.y = 0f;
                    if (!BuildPlacement.IsValid(playerId, def, pos, 0f)) continue;
                    if (CommandBus.Issue(new BuildCommand(playerId, key, pos, 0f))) return true;
                }
            }
            return false;
        }

        // ---------- Оборона ----------

        /// <summary>Враг у базы — бросаем на него резерв и ближние отряды.</summary>
        /// <summary>Ближайший видимый вооружённый враг у штаба (или null).</summary>
        Unit FindThreat(Unit hq)
        {
            Unit threat = null;
            float best = DefenseRadius * DefenseRadius;
            foreach (Unit u in Unit.All)
            {
                if (u.OwnerId != opponentId || !u.IsAlive || u.IsStructure || !u.Definition.HasWeapon) continue;
                if (!VisibilitySystem.IsVisibleTo(playerId, u)) continue;
                float d = (u.transform.position - hq.transform.position).sqrMagnitude;
                if (d < best)
                {
                    best = d;
                    threat = u;
                }
            }
            return threat;
        }

        bool TryDefend(Unit hq)
        {
            Unit threat = FindThreat(hq);
            if (threat == null)
            {
                // Угроза миновала: защитники возвращаются в резерв.
                for (int i = squads.Count - 1; i >= 0; i--)
                {
                    if (squads[i].Task != Task.Defend) continue;
                    pool.AddRange(squads[i].Ids);
                    squads.RemoveAt(i);
                }
                return false;
            }

            Status = "обороняет базу";
            var defenders = new List<int>(pool);
            pool.Clear();
            // Отряды, которые недалеко от базы, тоже разворачиваются.
            for (int i = squads.Count - 1; i >= 0; i--)
            {
                Squad s = squads[i];
                if (s.Task == Task.Defend) continue;
                if ((Centroid(s.Ids) - hq.transform.position).magnitude > 150f) continue;
                defenders.AddRange(s.Ids);
                squads.RemoveAt(i);
            }

            Squad defense = squads.Find(s => s.Task == Task.Defend);
            if (defense == null)
            {
                defense = new Squad { Task = Task.Defend };
                squads.Add(defense);
            }
            defense.Ids.AddRange(defenders);
            defense.StartSize = Mathf.Max(defense.StartSize, defense.Ids.Count);

            if (defense.DefendTarget != threat || Time.time - defense.LastOrderTime > ReorderInterval)
            {
                int[] ids = AliveIds(defense.Ids);
                if (ids.Length > 0) CommandBus.Issue(new AttackCommand(playerId, ids, threat.Id));
                defense.DefendTarget = threat;
                defense.LastOrderTime = Time.time;
            }
            return true;
        }

        // ---------- Отряды ----------

        void UpdateSquads(Unit hq)
        {
            Vector3 rally = RallyPoint(hq);
            for (int i = squads.Count - 1; i >= 0; i--)
            {
                Squad s = squads[i];
                int alive = CountAlive(s.Ids);
                if (alive == 0)
                {
                    squads.RemoveAt(i);
                    continue;
                }

                Vector3 center = Centroid(s.Ids);

                // Большие потери — отход к базе на пополнение.
                if (s.Task != Task.Retreat && s.Task != Task.Defend && alive <= Mathf.Max(1, s.StartSize * settings.RetreatFraction))
                {
                    s.Task = Task.Retreat;
                    Order(s, rally);
                    continue;
                }

                switch (s.Task)
                {
                    case Task.Retreat:
                        if ((center - rally).magnitude < 25f)
                        {
                            pool.AddRange(s.Ids);
                            squads.RemoveAt(i);
                        }
                        else if (Time.time - s.LastOrderTime > ReorderInterval) Order(s, rally);
                        break;

                    case Task.Capture:
                        // «Черепаха» держит взятую точку, остальные идут дальше.
                        if (s.Point == null || (s.Point.OwnerId == playerId && strategy != Strategy.Turtle)) AssignObjective(s, center);
                        else if (Time.time - s.LastOrderTime > ReorderInterval &&
                                 (center - s.Point.transform.position).magnitude > CapturePoint.Radius * 0.8f)
                            Order(s, s.Point.transform.position);
                        break;

                    case Task.Attack:
                        UpdateAttack(s, center);
                        break;
                }
            }
        }

        void UpdateAttack(Squad s, Vector3 center)
        {
            if (s.TargetStructure == null || !s.TargetStructure.IsAlive)
            {
                AssignObjective(s, center);
                return;
            }

            // Пока здание не видно — идём к нему. Увидели — приказ атаковать.
            if (VisibilitySystem.IsVisibleTo(playerId, s.TargetStructure))
            {
                if (!s.AttackOrdered || Time.time - s.LastOrderTime > ReorderInterval * 2f)
                {
                    int[] ids = AliveIds(s.Ids);
                    if (ids.Length > 0) CommandBus.Issue(new AttackCommand(playerId, ids, s.TargetStructure.Id));
                    s.AttackOrdered = true;
                    s.LastOrderTime = Time.time;
                }
            }
            else if (Time.time - s.LastOrderTime > ReorderInterval)
            {
                Vector3 target = s.TargetStructure.transform.position;
                Vector3 dir = center - target;
                dir.y = 0f;
                Vector3 approach = target + (dir.sqrMagnitude > 1f ? dir.normalized : Vector3.forward) * 35f;
                Order(s, approach);
                s.AttackOrdered = false;
            }
        }

        /// <summary>Следующая цель отряда: ближайшая не наша точка, а когда точки наши — база игрока.</summary>
        void AssignObjective(Squad s, Vector3 from)
        {
            CapturePoint point = ChoosePoint(from, s);
            if (point != null)
            {
                s.Task = Task.Capture;
                s.Point = point;
                s.TargetStructure = null;
                Order(s, point.transform.position);
                Status = $"идёт на точку «{point.DisplayName}»";
                return;
            }

            Unit structure = ChooseEnemyStructure(from);
            if (structure != null)
            {
                s.Task = Task.Attack;
                s.Point = null;
                s.TargetStructure = structure;
                s.AttackOrdered = false;
                s.LastOrderTime = -100f;
                Status = "атакует базу";
                UpdateAttack(s, from);
            }
        }

        CapturePoint ChoosePoint(Vector3 from, Squad self)
        {
            CapturePoint best = null;
            float bestScore = float.MaxValue;
            foreach (CapturePoint p in CapturePoint.All)
            {
                if (p.OwnerId == playerId) continue;
                float score = (p.transform.position - from).magnitude;
                // На точку, куда уже идёт другой отряд, второй посылаем неохотно.
                foreach (Squad other in squads)
                    if (other != self && other.Task == Task.Capture && other.Point == p) score += 150f;
                // Точки игрока опаснее ничьих.
                if (p.OwnerId == opponentId) score += 40f;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = p;
                }
            }
            return best;
        }

        Unit ChooseEnemyStructure(Vector3 from)
        {
            Unit best = null;
            float bestD = float.MaxValue;
            foreach (Unit u in Unit.All)
            {
                if (u.OwnerId != opponentId || !u.IsAlive || !u.IsStructure) continue;
                float d = (u.transform.position - from).sqrMagnitude;
                if (d < bestD)
                {
                    bestD = d;
                    best = u;
                }
            }
            return best;
        }

        /// <summary>Отряд идёт сразу на ближайшую постройку игрока, мимо точек.</summary>
        void DirectAssault(Squad s)
        {
            Unit structure = ChooseEnemyStructure(Centroid(s.Ids));
            if (structure == null) return;
            s.Task = Task.Attack;
            s.Point = null;
            s.TargetStructure = structure;
            s.AttackOrdered = false;
            s.LastOrderTime = -100f;
            UpdateAttack(s, Centroid(s.Ids));
        }

        void Order(Squad s, Vector3 destination)
        {
            int[] ids = AliveIds(s.Ids);
            if (ids.Length == 0) return;
            CommandBus.Issue(new MoveCommand(playerId, ids, destination));
            s.LastOrderTime = Time.time;
        }

        /// <summary>
        /// Новые отряды из резерва: сначала маленькие группы захвата на ничьи точки,
        /// после задержки — волны, которые растут с каждым разом.
        /// </summary>
        void FormSquads(Unit hq)
        {
            int ready = CountAlive(pool);
            bool waveReady = elapsed >= settings.FirstWaveDelay && ready >= waveSize;
            if (waveReady)
            {
                Squad wave = TakeSquad(ready);
                wave.StartSize = wave.Ids.Count;
                squads.Add(wave);
                AssignObjective(wave, RallyPoint(hq));
                wavesSent++;
                waveSize = Mathf.Min(settings.MaxWaveSize, waveSize + 1);
                // Раш — минимум точек, прямо на базу. Дальше стратегия может тайно смениться.
                if (strategy == Strategy.Rush && wavesSent == 1) DirectAssault(wave);
                if (Random.value < 0.3f) ChooseStrategy(first: false);
                Status = $"волна {wavesSent}: {wave.Ids.Count} юнитов";
                return;
            }

            // Ничья точка без отряда — посылаем небольшую группу захвата.
            if (ready < CaptureSquadSize) return;
            foreach (CapturePoint p in CapturePoint.All)
            {
                if (p.OwnerId >= 0) continue;
                if (squads.Exists(s => s.Task == Task.Capture && s.Point == p)) continue;
                Squad squad = TakeSquad(CaptureSquadSize);
                squad.StartSize = squad.Ids.Count;
                squad.Task = Task.Capture;
                squad.Point = p;
                squads.Add(squad);
                Order(squad, p.transform.position);
                Status = $"захватывает точку «{p.DisplayName}»";
                return;
            }

            Status = elapsed < settings.FirstWaveDelay
                ? $"копит силы, первая волна через {Mathf.CeilToInt(settings.FirstWaveDelay - elapsed)} с"
                : $"копит силы: {ready}/{waveSize}";
        }

        /// <summary>Берёт из резерва count юнитов; пехота для захвата идёт первой.</summary>
        Squad TakeSquad(int count)
        {
            var squad = new Squad();
            pool.Sort((a, b) =>
            {
                Unit.TryGet(a, out Unit ua);
                Unit.TryGet(b, out Unit ub);
                int ia = ua != null && ua.IsInfantry ? 0 : 1;
                int ib = ub != null && ub.IsInfantry ? 0 : 1;
                return ia != ib ? ia.CompareTo(ib) : a.CompareTo(b);
            });
            for (int i = 0; i < pool.Count && squad.Ids.Count < count; i++)
            {
                if (!IsUsable(pool[i])) continue; // раненые остаются в резерве
                squad.Ids.Add(pool[i]);
                pool.RemoveAt(i);
                i--;
            }
            return squad;
        }
    }
}
