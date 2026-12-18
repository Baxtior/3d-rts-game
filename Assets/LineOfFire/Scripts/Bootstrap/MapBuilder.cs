using System.Collections.Generic;
using LineOfFire.Combat;
using LineOfFire.Containers;
using LineOfFire.Core;
using LineOfFire.Economy;
using Unity.AI.Navigation;
using UnityEngine;
using UnityEngine.AI;

namespace LineOfFire.Bootstrap
{
    /// <summary>
    /// Карта «Ольховая переправа», 600 × 600 м, на двоих.
    ///
    /// Карта симметрична поворотом на 180° вокруг центра: всё, что стоит на юге у «Эгиды»,
    /// зеркально стоит на севере у «Монолита». Так ни у кого нет преимущества.
    ///
    /// Посередине с запада на восток течёт река. Переправы: широкий центральный мост (точка «Чарли»),
    /// два узких моста на флангах и два брода у краёв карты. У каждой стороны свой посёлок
    /// с точкой на фланге, ферма с точкой на другом фланге, холмы для обзора, лес и склад топлива у базы.
    /// Ещё два склада топлива стоят у бродов — за них стоит побороться.
    ///
    /// Всё из примитивов: когда появятся модели, их можно будет поставить на те же места.
    /// </summary>
    public class MapBuilder
    {
        public const float HalfSize = 300f;
        public const string MapName = "Ольховая переправа";

        // Река: полоса |z| < RiverHalfWidth, переправы — промежутки по X.
        public const float RiverHalfWidth = 7f;
        static readonly Vector2[] Crossings =
        {
            new Vector2(-250f, -232f), // западный брод
            // Ширина мостов реальная: под дорогу 6 м — 8 м, под главную дорогу 9 м — 14 м.
            new Vector2(-146f, -138f), // западный мост
            new Vector2(-7f, 7f),      // центральный мост
            new Vector2(138f, 146f),   // восточный мост
            new Vector2(232f, 250f)    // восточный брод
        };

        // Базы и стартовые позиции (юг; север — зеркально).
        public static readonly Vector3 SouthHq = new Vector3(0f, 0f, -262f);
        public static readonly Vector3 SouthTruck = new Vector3(22f, 0f, -246f);
        public static readonly Vector3 SouthArmy = new Vector3(0f, 0f, -212f);

        static readonly Color GroundColor = new Color(0.36f, 0.42f, 0.27f);
        static readonly Color FieldColor = new Color(0.52f, 0.5f, 0.3f);
        static readonly Color RoadColor = new Color(0.45f, 0.4f, 0.32f);
        static readonly Color WaterColor = new Color(0.22f, 0.38f, 0.5f);
        static readonly Color FordColor = new Color(0.38f, 0.5f, 0.55f);
        static readonly Color BridgeColor = new Color(0.4f, 0.34f, 0.27f);
        static readonly Color HouseColor = new Color(0.62f, 0.58f, 0.52f);
        static readonly Color BarnColor = new Color(0.5f, 0.36f, 0.28f);
        static readonly Color TreeColor = new Color(0.18f, 0.32f, 0.16f);
        static readonly Color TrunkColor = new Color(0.3f, 0.22f, 0.15f);
        static readonly Color RockColor = new Color(0.45f, 0.45f, 0.45f);
        static readonly Color WallColor = new Color(0.52f, 0.5f, 0.46f);
        static readonly Color HillColor = new Color(0.4f, 0.45f, 0.28f);
        static readonly Color DepotColor = new Color(0.35f, 0.38f, 0.3f);
        static readonly Color FuelTankColor = new Color(0.75f, 0.6f, 0.2f);

        readonly Transform environment;
        readonly List<CoverObject> covers = new List<CoverObject>();
        readonly System.Random rnd = new System.Random(1337); // фиксированное зерно — карта всегда одинаковая
        readonly List<Vector3> keepClear = new List<Vector3>(); // места, где не растут деревья
        int houseCount;

        /// <summary>Картинка карты для мини-карты (вид сверху, юг внизу).</summary>
        public Texture2D Minimap { get; }
        const int MinimapSize = 256;
        readonly Color32[] minimapPixels = new Color32[MinimapSize * MinimapSize];

        public MapBuilder(Transform environmentRoot)
        {
            environment = environmentRoot;
            Minimap = new Texture2D(MinimapSize, MinimapSize, TextureFormat.RGBA32, false)
            {
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp
            };
        }

        /// <summary>Точка на другой половине карты (поворот на 180°).</summary>
        public static Vector3 Mirror(Vector3 p) => new Vector3(-p.x, p.y, -p.z);

        public void Build()
        {
            FillMinimap(GroundColor);
            GameObject ground = BuildGround();

            // Сначала то, что задаёт «скелет» карты: дороги, поля, река с переправами.
            BuildRoads();
            BuildRiver();

            // Места, где не должно быть деревьев: точки, базы, переправы.
            keepClear.Add(SouthHq);
            keepClear.Add(SouthArmy);
            foreach (Vector2 c in Crossings) keepClear.Add(new Vector3((c.x + c.y) / 2f, 0f, 0f));

            // Юг и, зеркально, север.
            for (int side = 0; side < 2; side++)
            {
                BuildBase(side);
                BuildBridgeheadVillage(side);
                BuildFlankVillage(side);
                BuildFarm(side);
                BuildHills(side);
                BuildSupplyDepots(side);
                BuildForests(side);
                BuildRocks(side);
            }

            // Коллайдеры должны встать на места до расчёта сетки и точек укрытий.
            Physics.SyncTransforms();
            BakeNavMesh(ground);
            // Ради FPS: неподвижная база склеивается в несколько больших мешей (после сетки навигации,
            // которая читает исходные меши).
            foreach (GameObject compound in compounds) StaticBatchingUtility.Combine(compound);
            CoverPoints.Generate(covers);

            BuildCapturePoint("Чарли", Vector3.zero);
            BuildCapturePoint("Альфа", new Vector3(-150f, 0f, -88f));
            BuildCapturePoint("Эхо", Mirror(new Vector3(-150f, 0f, -88f)));
            BuildCapturePoint("Браво", new Vector3(160f, 0f, -112f));
            BuildCapturePoint("Дельта", Mirror(new Vector3(160f, 0f, -112f)));

            Minimap.SetPixels32(minimapPixels);
            Minimap.Apply(false);
        }

        // ---------- Земля, дороги, река ----------

        GameObject BuildGround()
        {
            GameObject ground = GameObject.CreatePrimitive(PrimitiveType.Plane);
            ground.name = "Ground";
            ground.transform.SetParent(environment);
            // Plane по умолчанию 10 × 10 м.
            ground.transform.localScale = new Vector3(HalfSize / 5f, 1f, HalfSize / 5f);
            Material textured = GroundMaterial();
            if (textured != null) ground.GetComponent<Renderer>().sharedMaterial = textured;
            else Paint(ground, GroundColor);
            return ground;
        }

        /// <summary>
        /// Текстура земли "Forest Ground 05" (Poly Haven, CC0) из Resources/Textures/Ground
        /// с шейдером без видимых повторов. Нет текстуры или шейдера — земля однотонная.
        /// </summary>
        static Material GroundMaterial() => TexturedMaterial("Ground", 6f, 17f, 0.18f);

        static Material roadMaterial;
        static bool roadMaterialLoaded;

        /// <summary>Гравий "Gravel Stones" (Poly Haven, CC0) на дорогах, тот же шейдер без повторов. Один на все дороги.</summary>
        static Material RoadMaterial()
        {
            if (!roadMaterialLoaded)
            {
                roadMaterialLoaded = true;
                roadMaterial = TexturedMaterial("Road", 2.5f, 7f, 0.12f);
            }
            return roadMaterial;
        }

        /// <summary>
        /// Материал из Resources/Textures/&lt;name&gt;/&lt;name&gt;_Albedo (+ _Normal, _ARM, если есть) с шейдером Ground.
        /// tile, tile2 — размеры повторов текстуры в метрах, macro — сила крупных пятен.
        /// </summary>
        static Material TexturedMaterial(string name, float tile, float tile2, float macro)
        {
            Shader shader = Resources.Load<Shader>("Shaders/Ground");
            Texture2D albedo = Resources.Load<Texture2D>($"Textures/{name}/{name}_Albedo");
            if (shader == null || albedo == null || !shader.isSupported) return null;
            var mat = new Material(shader) { name = name };
            mat.SetTexture("_MainTex", albedo);
            Texture2D normal = Resources.Load<Texture2D>($"Textures/{name}/{name}_Normal");
            if (normal != null) mat.SetTexture("_BumpMap", normal);
            Texture2D arm = Resources.Load<Texture2D>($"Textures/{name}/{name}_ARM");
            if (arm != null) mat.SetTexture("_ARM", arm);
            mat.SetFloat("_Tile", tile);
            mat.SetFloat("_Tile2", tile2);
            mat.SetFloat("_Macro", macro);
            return mat;
        }

        void BuildRoads()
        {
            // Дорога от базы к базе через центральный мост и дороги к флангам. Только картинка: ходить по ней можно везде.
            Road(SouthHq + Vector3.forward * 10f, Vector3.zero, 9f);
            Road(Vector3.zero, Mirror(SouthHq + Vector3.forward * 10f), 9f);
            for (int side = 0; side < 2; side++)
            {
                Road(S(side, new Vector3(0f, 0f, -200f)), S(side, new Vector3(-150f, 0f, -88f)), 6f);
                Road(S(side, new Vector3(-150f, 0f, -88f)), S(side, new Vector3(-142f, 0f, 0f)), 6f);
                Road(S(side, new Vector3(0f, 0f, -200f)), S(side, new Vector3(160f, 0f, -112f)), 6f);
                Road(S(side, new Vector3(160f, 0f, -112f)), S(side, new Vector3(142f, 0f, 0f)), 6f);
                Road(S(side, new Vector3(-150f, 0f, -88f)), S(side, new Vector3(-241f, 0f, -20f)), 5f);
            }
        }

        void Road(Vector3 from, Vector3 to, float width)
        {
            Vector3 dir = to - from;
            float length = dir.magnitude;
            Renderer road = Flat("Road", (from + to) / 2f, new Vector3(width, length), Quaternion.LookRotation(dir).eulerAngles.y, RoadColor, 0.015f);
            Material asphalt = RoadMaterial();
            if (asphalt != null) road.sharedMaterial = asphalt;
            MinimapLine(from, to, width, RoadColor);
        }

        void BuildRiver()
        {
            // Вода — только картинка. Непроходимой реку делают невидимые препятствия, вырезающие навигационную сетку:
            // они не закрывают обзор, поэтому через реку можно смотреть и стрелять.
            Flat("River", Vector3.zero, new Vector3(HalfSize * 2f, RiverHalfWidth * 2f), 0f, WaterColor, 0.02f);
            MinimapRect(Vector3.zero, new Vector2(HalfSize * 2f, RiverHalfWidth * 2f), WaterColor);

            float x = -HalfSize;
            foreach (Vector2 c in Crossings)
            {
                RiverBlock(x, c.x);
                x = c.y;
            }
            RiverBlock(x, HalfSize);

            for (int i = 0; i < Crossings.Length; i++)
            {
                Vector2 c = Crossings[i];
                bool ford = i == 0 || i == Crossings.Length - 1;
                Vector3 center = new Vector3((c.x + c.y) / 2f, 0f, 0f);
                var size = new Vector2(c.y - c.x, RiverHalfWidth * 2f + (ford ? 0f : 4f));
                if (ford)
                {
                    Flat("Ford", center, size, 0f, FordColor, 0.025f);
                    MinimapRect(center, size, FordColor);
                }
                else
                {
                    Flat("Bridge", center, size, 0f, BridgeColor, 0.06f);
                    MinimapRect(center, size, BridgeColor);
                    // Перила — низкие, обзор не закрывают, но немного прикрывают.
                    for (int s = -1; s <= 1; s += 2)
                        Box("Rail", center + new Vector3(s * (size.x / 2f - 0.3f), 0f, 0f), new Vector3(0.4f, 0.9f, size.y),
                            BridgeColor, CoverType.Light, minimap: false);
                }
            }
        }

        void RiverBlock(float x0, float x1)
        {
            if (x1 - x0 < 0.5f) return;
            var go = new GameObject("RiverBlock");
            go.transform.SetParent(environment);
            go.transform.position = new Vector3((x0 + x1) / 2f, 0f, 0f);
            var obstacle = go.AddComponent<NavMeshObstacle>();
            obstacle.shape = NavMeshObstacleShape.Box;
            obstacle.size = new Vector3(x1 - x0, 4f, RiverHalfWidth * 2f);
            obstacle.center = new Vector3(0f, 2f, 0f);
            obstacle.carving = true;
            obstacle.carveOnlyStationary = true;
        }

        // ---------- Постройки ----------

        /// <summary>Посёлок у центрального моста: дома вдоль берега и низкие стенки у реки.</summary>
        void BuildBridgeheadVillage(int side)
        {
            Vector3[] houses =
            {
                new Vector3(-34f, 0f, -30f), new Vector3(-18f, 0f, -36f), new Vector3(22f, 0f, -32f),
                new Vector3(38f, 0f, -40f), new Vector3(-30f, 0f, -56f)
            };
            for (int i = 0; i < houses.Length; i++)
                House(S(side, houses[i]), new Vector3(9f + (i % 2) * 2f, 5f + (i % 3) * 1.5f, 10f));

            // Стенки у берега: укрытие для тех, кто держит мост или идёт на него.
            Box("RiverWall", S(side, new Vector3(-30f, 0f, -14f)), new Vector3(16f, 1.2f, 0.6f), WallColor, CoverType.Heavy);
            Box("RiverWall", S(side, new Vector3(30f, 0f, -14f)), new Vector3(16f, 1.2f, 0.6f), WallColor, CoverType.Heavy);
            Box("RiverWall", S(side, new Vector3(-78f, 0f, -16f)), new Vector3(12f, 1.2f, 0.6f), WallColor, CoverType.Heavy);
            Box("RiverWall", S(side, new Vector3(82f, 0f, -18f)), new Vector3(12f, 1.2f, 0.6f), WallColor, CoverType.Heavy);
            keepClear.Add(S(side, new Vector3(0f, 0f, -38f)));
        }

        /// <summary>Посёлок на фланге с точкой «Альфа» (у «Монолита» — «Эхо»).</summary>
        void BuildFlankVillage(int side)
        {
            Vector3 c = new Vector3(-150f, 0f, -88f);
            keepClear.Add(S(side, c));
            Vector3[] houses =
            {
                new Vector3(-24f, 0f, -14f), new Vector3(-8f, 0f, -22f), new Vector3(16f, 0f, -16f),
                new Vector3(-20f, 0f, 18f), new Vector3(4f, 0f, 22f), new Vector3(26f, 0f, 14f)
            };
            for (int i = 0; i < houses.Length; i++)
                House(S(side, c + houses[i]), new Vector3(8f + (i % 3) * 2f, 5f + (i % 2) * 3f, 9f));
            Box("Wall", S(side, c + new Vector3(-36f, 0f, 2f)), new Vector3(0.6f, 1.2f, 14f), WallColor, CoverType.Heavy);
            Box("Wall", S(side, c + new Vector3(38f, 0f, -2f)), new Vector3(0.6f, 1.2f, 14f), WallColor, CoverType.Heavy);
        }

        /// <summary>Ферма с точкой «Браво» (у «Монолита» — «Дельта»): поля, каменные ограды, амбары.</summary>
        void BuildFarm(int side)
        {
            Vector3 c = new Vector3(160f, 0f, -112f);
            keepClear.Add(S(side, c));
            // Поля — только картинка.
            Field(S(side, c + new Vector3(-30f, 0f, 30f)), new Vector2(40f, 30f));
            Field(S(side, c + new Vector3(32f, 0f, 34f)), new Vector2(36f, 34f));
            Field(S(side, c + new Vector3(30f, 0f, -34f)), new Vector2(44f, 30f));

            Barn(S(side, c + new Vector3(-20f, 0f, -18f)), new Vector3(14f, 7f, 10f));
            Barn(S(side, c + new Vector3(4f, 0f, -26f)), new Vector3(10f, 5f, 8f));
            House(S(side, c + new Vector3(22f, 0f, 6f)), new Vector3(9f, 6f, 9f));

            // Каменные ограды полей — длинные низкие укрытия.
            Box("FieldWall", S(side, c + new Vector3(-30f, 0f, 46f)), new Vector3(40f, 1.1f, 0.6f), WallColor, CoverType.Heavy);
            Box("FieldWall", S(side, c + new Vector3(-51f, 0f, 30f)), new Vector3(0.6f, 1.1f, 30f), WallColor, CoverType.Heavy);
            Box("FieldWall", S(side, c + new Vector3(32f, 0f, 52f)), new Vector3(36f, 1.1f, 0.6f), WallColor, CoverType.Heavy);
            Box("FieldWall", S(side, c + new Vector3(52f, 0f, -34f)), new Vector3(0.6f, 1.1f, 30f), WallColor, CoverType.Heavy);
        }

        /// <summary>Военная база вокруг штаба (набор Oxygen3D в реальном размере).</summary>
        void BuildBase(int side)
        {
            if (side == 0) LineOfFire.Base.BaseSlots.Clear();
            Vector3 hq = S(side, SouthHq);
            Vector3 forward = side == 0 ? Vector3.forward : Vector3.back;
            GameObject compound = BaseCompound.Build(environment, hq, forward, covers);
            if (compound == null) return;
            compounds.Add(compound);
            // Деревья и камни в базе не растут.
            foreach (var r in compound.GetComponentsInChildren<Renderer>())
                if (r.bounds.size.x * r.bounds.size.z > 20f) keepClear.Add(new Vector3(r.bounds.center.x, 0f, r.bounds.center.z));
            foreach (var r in compound.GetComponentsInChildren<Renderer>())
            {
                string n = r.transform.parent != null ? r.transform.parent.name : r.name;
                if (n.StartsWith("Ground")) continue;
                MinimapRect(new Vector3(r.bounds.center.x, 0f, r.bounds.center.z), new Vector2(r.bounds.size.x, r.bounds.size.z), WallColor * 0.85f);
            }
        }

        void House(Vector3 position, Vector3 size)
        {
            houseCount++;
            GameObject house = Box($"House_{houseCount}", position, size, HouseColor, CoverType.Heavy);
            var garrison = house.AddComponent<GarrisonBuilding>();
            garrison.SetName($"Дом {houseCount}");
            keepClear.Add(position);
        }

        void Barn(Vector3 position, Vector3 size)
        {
            houseCount++;
            GameObject barn = Box($"Barn_{houseCount}", position, size, BarnColor, CoverType.Heavy);
            var garrison = barn.AddComponent<GarrisonBuilding>();
            garrison.SetName($"Амбар {houseCount}");
            keepClear.Add(position);
        }

        void Field(Vector3 center, Vector2 size)
        {
            Flat("Field", center, size, 0f, FieldColor, 0.01f);
            MinimapRect(center, size, FieldColor);
        }

        // ---------- Рельеф и растительность ----------

        void BuildHills(int side)
        {
            // Гряда у базы: с неё видно подходы к своему флангу.
            Hill("Hill", S(side, new Vector3(-92f, 0f, -175f)), 34f, 10f, 8f);
            // Холм у реки: с него простреливается центральный мост.
            Hill("Hill", S(side, new Vector3(72f, 0f, -64f)), 26f, 8f, 6f);
            // Высота над фермой.
            Hill("Hill", S(side, new Vector3(235f, 0f, -185f)), 30f, 9f, 9f);
        }

        void BuildForests(int side)
        {
            Forest(S(side, new Vector3(-62f, 0f, -118f)), 24f, 26);
            Forest(S(side, new Vector3(108f, 0f, -26f)), 16f, 14);
            Forest(S(side, new Vector3(-232f, 0f, -150f)), 34f, 34);
            Forest(S(side, new Vector3(-200f, 0f, -75f)), 14f, 10);
            Forest(S(side, new Vector3(250f, 0f, -255f)), 30f, 22);
            Forest(S(side, new Vector3(-150f, 0f, -250f)), 26f, 20);
            Forest(S(side, new Vector3(90f, 0f, -200f)), 18f, 14);
            // Лесополоса вдоль реки между центром и западным мостом.
            TreeLine(S(side, new Vector3(-118f, 0f, -24f)), S(side, new Vector3(-48f, 0f, -26f)), 16);
        }

        void Forest(Vector3 center, float radius, int count)
        {
            int placed = 0;
            for (int attempt = 0; attempt < count * 4 && placed < count; attempt++)
            {
                double a = rnd.NextDouble() * Mathf.PI * 2f;
                float d = Mathf.Sqrt((float)rnd.NextDouble()) * radius;
                Vector3 p = center + new Vector3(Mathf.Cos((float)a), 0f, Mathf.Sin((float)a)) * d;
                if (Tree(p)) placed++;
            }
        }

        void TreeLine(Vector3 from, Vector3 to, int count)
        {
            for (int i = 0; i < count; i++)
            {
                Vector3 p = Vector3.Lerp(from, to, i / (float)(count - 1));
                p += new Vector3((float)rnd.NextDouble() * 4f - 2f, 0f, (float)rnd.NextDouble() * 4f - 2f);
                Tree(p);
            }
        }

        bool Tree(Vector3 p)
        {
            if (Mathf.Abs(p.x) > HalfSize - 4f || Mathf.Abs(p.z) > HalfSize - 4f) return false;
            if (Mathf.Abs(p.z) < RiverHalfWidth + 4f) return false;
            foreach (Vector3 k in keepClear)
            {
                Vector3 d = p - k;
                if (d.x * d.x + d.z * d.z < 16f * 16f) return false;
            }

            // Дерево в реальном размере: ствол 0,4 м (он и укрытие, и препятствие), крона 4–6 м
            // с низом не ниже 4 м — под ней проходит и пехота, и техника. Всего 12–17 м.
            float h = 12f + (float)rnd.NextDouble() * 5f;
            float crown = 4f + (float)rnd.NextDouble() * 2f;
            GameObject tree = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            tree.name = "Tree";
            tree.transform.SetParent(environment);
            float crownCenter = h - crown * 0.65f; // крона вытянута в 1,3 раза: низ кроны не ниже 4 м
            tree.transform.position = p + Vector3.up * (crownCenter / 2f);
            tree.transform.localScale = new Vector3(0.4f, crownCenter / 2f, 0.4f);
            Paint(tree, TrunkColor);
            GameObject top = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            top.name = "Crown";
            Object.DestroyImmediate(top.GetComponent<Collider>());
            top.transform.SetParent(tree.transform.parent);
            top.transform.position = p + Vector3.up * crownCenter;
            top.transform.localScale = new Vector3(crown, crown * 1.3f, crown);
            Paint(top, TreeColor);
            var cover = tree.AddComponent<CoverObject>();
            cover.SetType(CoverType.Light);
            covers.Add(cover);
            MinimapCircle(p, 3f, TreeColor);
            return true;
        }

        void BuildRocks(int side)
        {
            // Высокие камни закрывают обзор, низкие — просто укрытие.
            Box("Rock", S(side, new Vector3(-110f, 0f, -52f)), new Vector3(10f, 3.5f, 7f), RockColor, CoverType.Heavy);
            Box("Rock", S(side, new Vector3(200f, 0f, -60f)), new Vector3(8f, 4f, 12f), RockColor, CoverType.Heavy);
            Box("Rock", S(side, new Vector3(40f, 0f, -150f)), new Vector3(6f, 1.4f, 5f), RockColor, CoverType.Heavy);
            Box("Rock", S(side, new Vector3(-30f, 0f, -110f)), new Vector3(7f, 1.3f, 4f), RockColor, CoverType.Heavy);
            Box("Rock", S(side, new Vector3(-268f, 0f, -70f)), new Vector3(9f, 3f, 9f), RockColor, CoverType.Heavy);
        }

        /// <summary>
        /// Холм — усечённый конус из своей сетки. Склон пологий, поэтому навигационная сетка
        /// проходит по нему, а коллайдер закрывает обзор тем, кто за холмом.
        /// </summary>
        void Hill(string name, Vector3 center, float baseRadius, float topRadius, float height)
        {
            const int segments = 32;
            var vertices = new List<Vector3>();
            var triangles = new List<int>();
            for (int i = 0; i < segments; i++)
            {
                float a = i * Mathf.PI * 2f / segments;
                var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
                vertices.Add(dir * baseRadius);
                vertices.Add(dir * topRadius + Vector3.up * height);
            }
            int top = vertices.Count;
            vertices.Add(Vector3.up * height);
            for (int i = 0; i < segments; i++)
            {
                int b0 = i * 2, t0 = i * 2 + 1;
                int b1 = (i + 1) % segments * 2, t1 = b1 + 1;
                triangles.AddRange(new[] { b0, t0, b1 });
                triangles.AddRange(new[] { b1, t0, t1 });
                triangles.AddRange(new[] { top, t1, t0 });
            }
            var mesh = new Mesh { name = name };
            mesh.SetVertices(vertices);
            mesh.SetTriangles(triangles, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();

            var go = new GameObject(name);
            go.transform.SetParent(environment);
            go.transform.position = center;
            go.AddComponent<MeshFilter>().sharedMesh = mesh;
            go.AddComponent<MeshRenderer>().sharedMaterial = Materials.Get(HillColor);
            go.AddComponent<MeshCollider>().sharedMesh = mesh;

            keepClear.Add(center);
            MinimapCircle(center, baseRadius, Color.Lerp(GroundColor, HillColor, 0.5f) * 1.1f);
            MinimapCircle(center, topRadius + (baseRadius - topRadius) * 0.4f, HillColor * 1.15f);
        }

        // ---------- Экономика на карте ----------

        void BuildSupplyDepots(int side)
        {
            // Склад у своей базы и склад у брода — подальше и рискованнее.
            Depot(side == 0 ? "Склад_Юг" : "Склад_Север", S(side, new Vector3(78f, 0f, -232f)));
            Depot(side == 0 ? "Склад_ЗападныйБрод" : "Склад_ВосточныйБрод", S(side, new Vector3(-238f, 0f, -26f)));
        }

        /// <summary>Склад топлива: бетонная площадка с цистернами. Грузовики возят отсюда топливо в штаб.</summary>
        void Depot(string name, Vector3 position)
        {
            keepClear.Add(position);
            GameObject pad = Box(name, position, new Vector3(8f, 2.5f, 8f), DepotColor, CoverType.Heavy);
            pad.AddComponent<SupplyDepot>();
            MinimapRect(position, new Vector2(10f, 10f), FuelTankColor);
            for (int i = 0; i < 2; i++)
            {
                GameObject tank = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                tank.name = "FuelTank";
                Object.DestroyImmediate(tank.GetComponent<Collider>());
                tank.transform.SetParent(pad.transform, false);
                tank.transform.localPosition = new Vector3(i == 0 ? -0.22f : 0.22f, 0.9f, 0f);
                tank.transform.localScale = new Vector3(0.3f, 0.5f, 0.3f);
                Paint(tank, FuelTankColor);
            }
        }

        /// <summary>Точка снабжения: круг захвата и флагшток. Коллайдеров нет — они не мешают ни ходьбе, ни обзору.</summary>
        void BuildCapturePoint(string name, Vector3 position)
        {
            var root = new GameObject($"CapturePoint_{name}");
            root.transform.SetParent(environment);
            root.transform.position = position;

            GameObject disc = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            disc.name = "Area";
            Object.DestroyImmediate(disc.GetComponent<Collider>());
            disc.transform.SetParent(root.transform, false);
            disc.transform.localScale = new Vector3(CapturePoint.Radius * 2f, 0.02f, CapturePoint.Radius * 2f);
            disc.transform.localPosition = new Vector3(0f, 0.08f, 0f);

            GameObject pole = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            pole.name = "Pole";
            Object.DestroyImmediate(pole.GetComponent<Collider>());
            pole.transform.SetParent(root.transform, false);
            pole.transform.localScale = new Vector3(0.15f, 3f, 0.15f);
            // На мосту флагшток ставим у перил, чтобы не мешал проходу.
            pole.transform.localPosition = new Vector3(position == Vector3.zero ? 10.5f : 0f, 3f, 0f);
            Paint(pole, new Color(0.2f, 0.2f, 0.2f));

            GameObject flag = GameObject.CreatePrimitive(PrimitiveType.Cube);
            flag.name = "Flag";
            Object.DestroyImmediate(flag.GetComponent<Collider>());
            flag.transform.SetParent(root.transform, false);
            flag.transform.localScale = new Vector3(0.05f, 1.1f, 1.8f);
            flag.transform.localPosition = pole.transform.localPosition + new Vector3(0f, 2.3f, 0.95f);

            root.AddComponent<CapturePoint>().Init(name, flag.GetComponent<Renderer>(), disc.GetComponent<Renderer>());
        }

        // ---------- Помощники ----------

        /// <summary>Точка на своей половине: side 0 — юг как есть, side 1 — север, зеркально.</summary>
        static Vector3 S(int side, Vector3 southPosition) => side == 0 ? southPosition : Mirror(southPosition);

        GameObject Box(string name, Vector3 basePosition, Vector3 size, Color color, CoverType cover, bool minimap = true)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(environment);
            go.transform.position = basePosition + Vector3.up * (size.y / 2f);
            go.transform.localScale = size;
            Paint(go, color);
            var coverObject = go.AddComponent<CoverObject>();
            coverObject.SetType(cover);
            covers.Add(coverObject);
            if (minimap) MinimapRect(basePosition, new Vector2(size.x, size.z), color * 0.85f);
            return go;
        }

        /// <summary>Плоская цветная полоса на земле без коллайдера (дорога, вода, поле).</summary>
        Renderer Flat(string name, Vector3 center, Vector2 size, float yaw, Color color, float height)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(environment);
            go.transform.position = new Vector3(center.x, height / 2f, center.z);
            go.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
            go.transform.localScale = new Vector3(size.x, height, size.y);
            var r = go.GetComponent<Renderer>();
            r.sharedMaterial = Materials.Get(color);
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            return r;
        }

        readonly List<GameObject> compounds = new List<GameObject>();

        void BakeNavMesh(GameObject ground)
        {
            // Сетка строится по всей геометрии сцены. Юниты и туман создаются ПОСЛЕ этого,
            // чтобы не попасть в сетку как препятствия.
            NavMeshSurface surface = ground.AddComponent<NavMeshSurface>();
            surface.collectObjects = CollectObjects.All;
            surface.BuildNavMesh();
        }

        static void Paint(GameObject go, Color color) => go.GetComponent<Renderer>().sharedMaterial = Materials.Get(color);

        // ---------- Мини-карта ----------

        static int ToPixel(float world) => Mathf.FloorToInt((world + HalfSize) / (HalfSize * 2f) * MinimapSize);

        void SetPixel(int x, int y, Color c)
        {
            if (x < 0 || y < 0 || x >= MinimapSize || y >= MinimapSize) return;
            minimapPixels[y * MinimapSize + x] = c;
        }

        void FillMinimap(Color c)
        {
            for (int i = 0; i < minimapPixels.Length; i++) minimapPixels[i] = c;
        }

        void MinimapRect(Vector3 center, Vector2 size, Color c)
        {
            int x0 = ToPixel(center.x - size.x / 2f), x1 = ToPixel(center.x + size.x / 2f);
            int y0 = ToPixel(center.z - size.y / 2f), y1 = ToPixel(center.z + size.y / 2f);
            for (int y = y0; y <= y1; y++)
                for (int x = x0; x <= x1; x++)
                    SetPixel(x, y, c);
        }

        void MinimapCircle(Vector3 center, float radius, Color c)
        {
            float px = MinimapSize / (HalfSize * 2f);
            int cx = ToPixel(center.x), cy = ToPixel(center.z);
            int r = Mathf.Max(1, Mathf.CeilToInt(radius * px));
            for (int y = -r; y <= r; y++)
                for (int x = -r; x <= r; x++)
                    if (x * x + y * y <= r * r) SetPixel(cx + x, cy + y, c);
        }

        void MinimapLine(Vector3 from, Vector3 to, float width, Color c)
        {
            float length = Vector3.Distance(from, to);
            int steps = Mathf.CeilToInt(length / 1.5f);
            for (int i = 0; i <= steps; i++)
                MinimapCircle(Vector3.Lerp(from, to, i / (float)steps), width / 2f, c);
        }
    }
}
