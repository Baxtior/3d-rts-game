using LineOfFire.Base;
using LineOfFire.Combat;
using LineOfFire.Core;
using LineOfFire.Economy;
using UnityEngine;
using UnityEngine.AI;

namespace LineOfFire.Units
{
    /// <summary>
    /// Создание юнитов и построек со всеми компонентами и визуальными заглушками.
    /// Используется и при старте боя, и при найме, и при строительстве.
    /// </summary>
    public static class UnitFactory
    {
        static readonly Color SelectionColor = new Color(0.3f, 1f, 0.4f);

        public static Unit Create(UnitDefinition def, Faction faction, int owner, Vector3 position, Vector3 facing,
                                  bool underConstruction = false)
        {
            FactionRoster.Apply(def, faction);
            Color color = PlayerColors.For(owner);
            facing.y = 0f;
            if (facing.sqrMagnitude < 0.01f) facing = Vector3.forward;

            // Корневой объект без масштаба: у NavMeshAgent размеры задаются явно.
            var root = new GameObject($"{def.displayName}_{owner}");
            root.transform.position = position;
            root.transform.rotation = Quaternion.LookRotation(facing);

            Transform body = def.isStructure ? BuildStructureVisual(root, def, color)
                           : def.isHelicopter ? BuildHelicopterVisual(root, def, color)
                           : def.isDrone ? BuildDroneVisual(root, def, color)
                           : def.isVehicle ? BuildVehicleVisual(root, def, color)
                           : BuildInfantryVisual(root, def, color);

            // Коллайдер для клика мышью (у построек — по габаритам, он же укрытие и препятствие обзору).
            if (def.isStructure)
            {
                var box = root.AddComponent<BoxCollider>();
                box.size = def.footprint;
                box.center = new Vector3(0f, def.footprint.y / 2f, 0f);
                root.AddComponent<CoverObject>().SetType(CoverType.Heavy);
            }
            else
            {
                // По реальным габаритам (bodySize): техника и дроны — коробка, боец — капсула.
                Vector3 size = def.bodySize;
                if (def.isVehicle || def.isDrone)
                {
                    var box = root.AddComponent<BoxCollider>();
                    box.size = size;
                    box.center = def.isDrone ? Vector3.zero : new Vector3(0f, size.y / 2f, 0f);
                }
                else
                {
                    var col = root.AddComponent<CapsuleCollider>();
                    col.radius = size.x / 2f;
                    col.height = size.y;
                    col.center = new Vector3(0f, size.y / 2f, 0f);
                }
            }

            // Кольцо выделения
            GameObject ring = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            ring.name = "SelectionRing";
            Object.DestroyImmediate(ring.GetComponent<Collider>());
            ring.transform.SetParent(root.transform, false);
            // Рамка выделения по реальным габаритам с небольшим запасом: у техники — овал вокруг корпуса.
            Vector2 ringSize = def.isStructure ? new Vector2(def.footprint.x + 3f, def.footprint.z + 3f)
                             : def.isVehicle ? new Vector2(def.bodySize.x + 1.2f, def.bodySize.z + 1.2f)
                             : Vector2.one * (Mathf.Max(def.bodySize.x, def.bodySize.z) + 0.5f);
            ring.transform.localScale = new Vector3(ringSize.x, 0.02f, ringSize.y);
            ring.transform.localPosition = new Vector3(0f, 0.03f, 0f);
            Paint(ring, SelectionColor);

            // RequireComponent у Unit добавит NavMeshAgent сам.
            Unit unit = root.AddComponent<Unit>();
            unit.Configure(def, faction, owner, ring);

            if (def.produces.Length > 0) root.AddComponent<ProductionQueue>();
            if (def.isTruck) root.AddComponent<SupplyTruck>();

            if (def.isStructure)
            {
                Physics.SyncTransforms();
                if (underConstruction)
                {
                    unit.BeginConstruction();
                    unit.Constructed += OnStructureConstructed;
                }
                else
                {
                    OnStructureConstructed(unit);
                }
            }
            else
            {
                unit.PlaceOnNavMesh(position);
            }
            return unit;
        }

        public static Unit Create(string key, Faction faction, int owner, Vector3 position, Vector3 facing,
                                  bool underConstruction = false) =>
            Create(UnitCatalog.Get(key, faction), faction, owner, position, facing, underConstruction);

        static void OnStructureConstructed(Unit structure)
        {
            // Готовая постройка становится укрытием: вокруг неё появляются точки укрытий.
            var cover = structure.GetComponent<CoverObject>();
            if (cover != null) CoverPoints.Add(cover);
        }

        // ---------- Визуальные заглушки ----------

        static Transform BuildInfantryVisual(GameObject root, UnitDefinition def, Color color)
        {
            GameObject body;
            GameObject model = SoldierModels.Create(def.height, color);
            if (model != null)
            {
                // "Body" — пустой узел в середине роста, как у капсулы: Unit кладёт его набок
                // у раненых и сжимает по высоте у подавленных. Модель висит под ним ногами в земле.
                body = new GameObject("Body");
                body.transform.SetParent(root.transform, false);
                body.transform.localPosition = new Vector3(0f, def.height / 2f, 0f);
                model.transform.SetParent(body.transform, false);
                model.transform.localPosition = new Vector3(0f, -def.height / 2f, 0f);
                // Цвет игрока — оттенок формы (см. SoldierModels.TeamTint).
            }
            else
            {
                body = Primitive(PrimitiveType.Capsule, "Body", root.transform);
                body.transform.localScale = new Vector3(0.6f, def.height / 2f, 0.6f);
                body.transform.localPosition = new Vector3(0f, def.height / 2f, 0f);
                Paint(body, color);
            }

            // Пулемётчиков отличаем тёмным "стволом".
            if (def.weapon.burstSize >= 6)
            {
                GameObject gun = Primitive(PrimitiveType.Cube, "MG", root.transform);
                gun.transform.localScale = new Vector3(0.15f, 0.15f, 1.1f);
                gun.transform.localPosition = new Vector3(0.3f, 1.2f, 0.4f);
                Paint(gun, new Color(0.1f, 0.1f, 0.1f));
            }

            // Гранатомётчика — трубой на плече.
            if (def.weapon.vsArmor >= 1f)
            {
                GameObject tube = Primitive(PrimitiveType.Cylinder, "RPG", root.transform);
                tube.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                tube.transform.localScale = new Vector3(0.18f, 0.6f, 0.18f);
                tube.transform.localPosition = new Vector3(0.28f, 1.55f, 0.1f);
                Paint(tube, new Color(0.25f, 0.3f, 0.2f));
            }

            // Медика — белой повязкой.
            if (def.isMedic)
            {
                GameObject band = Primitive(PrimitiveType.Cylinder, "MedicBand", body.transform);
                if (model != null)
                {
                    // Повязка на левом плече (у Body масштаб 1, размеры в метрах).
                    band.transform.localScale = new Vector3(0.16f, 0.05f, 0.16f);
                    band.transform.localPosition = new Vector3(-0.24f, def.height * 0.25f, 0f);
                }
                else
                {
                    band.transform.localScale = new Vector3(1.05f, 0.08f, 1.05f);
                    band.transform.localPosition = new Vector3(0f, 0.35f, 0f);
                }
                Paint(band, Color.white);
            }

            // Инженера — лопатой за спиной.
            if (def.isEngineer)
            {
                GameObject shovel = Primitive(PrimitiveType.Cube, "Shovel", root.transform);
                shovel.transform.localRotation = Quaternion.Euler(0f, 0f, 25f);
                shovel.transform.localScale = new Vector3(0.08f, 1.1f, 0.08f);
                shovel.transform.localPosition = new Vector3(-0.2f, 1.1f, -0.35f);
                Paint(shovel, new Color(0.45f, 0.32f, 0.18f));
                GameObject blade = Primitive(PrimitiveType.Cube, "ShovelBlade", root.transform);
                blade.transform.localScale = new Vector3(0.28f, 0.32f, 0.05f);
                blade.transform.localPosition = new Vector3(-0.45f, 1.6f, -0.35f);
                Paint(blade, new Color(0.3f, 0.3f, 0.32f));
            }
            return body.transform;
        }

        static Transform BuildVehicleVisual(GameObject root, UnitDefinition def, Color color)
        {
            if (def.key == "tank" || def.key == "apc")
            {
                // Настоящие модели T-80 и БТР-80 (башня, ствол и колёса анимируются TankAnimator).
                // Нет модели — коробки ниже.
                GameObject model = def.key == "tank" ? TankModels.Create(color) : BtrModels.Create(color);
                if (model != null)
                {
                    var modelBody = new GameObject("Body");
                    modelBody.transform.SetParent(root.transform, false);
                    model.transform.SetParent(modelBody.transform, false);
                    return modelBody.transform;
                }
            }

            GameObject body = Primitive(PrimitiveType.Cube, "Body", root.transform);
            if (def.isTruck)
            {
                // Габариты как у Урал-4320 с тентом: 7,4 x 2,5 x 2,9 м.
                body.transform.localScale = new Vector3(2.5f, 2.9f, 5.6f);
                body.transform.localPosition = new Vector3(0f, 1.45f, -0.8f);
                Paint(body, new Color(0.45f, 0.43f, 0.35f));

                // Кабина в цвете игрока.
                GameObject cab = Primitive(PrimitiveType.Cube, "Cab", root.transform);
                cab.transform.localScale = new Vector3(2.5f, 2.6f, 1.7f);
                cab.transform.localPosition = new Vector3(0f, 1.3f, 2.85f);
                Paint(cab, color);
            }
            else if (def.ewRadius > 0f)
            {
                // Станция РЭБ: кузов-фургон, мачта с антеннами и полупрозрачный круг зоны подавления.
                // Габариты как у станции РЭБ на шасси КамАЗ: 8,5 x 2,5 x 3,4 м, мачта ещё 3,6 м.
                body.transform.localScale = new Vector3(2.5f, 3.4f, 8.5f);
                body.transform.localPosition = new Vector3(0f, 1.7f, 0f);
                Paint(body, color);

                GameObject mast = Primitive(PrimitiveType.Cylinder, "Mast", root.transform);
                mast.transform.localScale = new Vector3(0.15f, 1.8f, 0.15f);
                mast.transform.localPosition = new Vector3(0f, 5.2f, -2.5f);
                Paint(mast, new Color(0.2f, 0.2f, 0.2f));
                for (int i = 0; i < 3; i++)
                {
                    GameObject bar = Primitive(PrimitiveType.Cube, "Antenna", root.transform);
                    bar.transform.localScale = new Vector3(1.6f - i * 0.4f, 0.08f, 0.08f);
                    bar.transform.localPosition = new Vector3(0f, 5.8f + i * 0.6f, -2.5f);
                    Paint(bar, new Color(0.2f, 0.2f, 0.2f));
                }

                GameObject zone = Primitive(PrimitiveType.Cylinder, "EwZone", root.transform);
                zone.transform.localScale = new Vector3(def.ewRadius * 2f, 0.01f, def.ewRadius * 2f);
                zone.transform.localPosition = new Vector3(0f, 0.08f, 0f);
                zone.GetComponent<Renderer>().sharedMaterial =
                    Materials.GetTransparent(new Color(0.6f, 0.3f, 1f, 0.12f));
                zone.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
            else if (def.key == "tank")
            {
                // Низкий широкий корпус, башня и длинный ствол.
                body.transform.localScale = new Vector3(3.4f, 1.6f, 7f);
                body.transform.localPosition = new Vector3(0f, 0.8f, 0f);
                Paint(body, color);

                GameObject turret = Primitive(PrimitiveType.Cube, "Turret", root.transform);
                turret.transform.localScale = new Vector3(2.4f, 0.9f, 2.8f);
                turret.transform.localPosition = new Vector3(0f, 2.05f, -0.4f);
                Paint(turret, new Color(color.r * 0.85f, color.g * 0.85f, color.b * 0.85f));

                GameObject barrel = Primitive(PrimitiveType.Cylinder, "Barrel", root.transform);
                barrel.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                barrel.transform.localScale = new Vector3(0.22f, 2.4f, 0.22f);
                barrel.transform.localPosition = new Vector3(0f, 2.1f, 3.3f);
                Paint(barrel, new Color(0.15f, 0.15f, 0.15f));
            }
            else
            {
                body.transform.localScale = new Vector3(2.6f, 2.2f, 6.5f);
                body.transform.localPosition = new Vector3(0f, 1.1f, 0f);
                Paint(body, color);
            }
            return body.transform;
        }

        /// <summary>
        /// Дрон: корпус в цвете игрока и четыре винта на лучах. FPV — меньше и с зарядом снизу.
        /// Размах по винтам ≈ 1,82 x size: разведчик 0,8 м (квадрокоптер класса Matrice), FPV 0,35 м (7 дюймов).
        /// </summary>
        static Transform BuildHelicopterVisual(GameObject root, UnitDefinition def, Color color)
        {
            GameObject model = HelicopterModels.Create(color);
            if (model == null) return BuildDroneVisual(root, def, color);
            model.name = "Body";
            model.transform.SetParent(root.transform, false);
            return model.transform;
        }

        static Transform BuildDroneVisual(GameObject root, UnitDefinition def, Color color)
        {
            bool fpv = def.weapon.kamikaze;
            float size = fpv ? 0.19f : 0.44f;
            GameObject body = Primitive(PrimitiveType.Cube, "Body", root.transform);
            body.transform.localScale = new Vector3(size * 0.5f, size * 0.25f, size * 0.7f);
            body.transform.localPosition = Vector3.zero;
            Paint(body, color);

            for (int i = 0; i < 4; i++)
            {
                float angle = 45f + i * 90f;
                Vector3 dir = Quaternion.Euler(0f, angle, 0f) * Vector3.forward;
                GameObject arm = Primitive(PrimitiveType.Cube, "Arm", root.transform);
                arm.transform.localRotation = Quaternion.Euler(0f, angle, 0f);
                arm.transform.localScale = new Vector3(size * 0.07f, size * 0.05f, size * 0.9f);
                arm.transform.localPosition = dir * size * 0.45f;
                Paint(arm, new Color(0.15f, 0.15f, 0.15f));

                GameObject rotor = Primitive(PrimitiveType.Cylinder, "Rotor", root.transform);
                rotor.transform.localScale = new Vector3(size * 0.55f, 0.01f, size * 0.55f);
                rotor.transform.localPosition = dir * size * 0.9f + Vector3.up * size * 0.07f;
                Paint(rotor, new Color(0.35f, 0.35f, 0.35f));
            }

            if (fpv)
            {
                GameObject charge = Primitive(PrimitiveType.Cylinder, "Charge", root.transform);
                charge.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                // Выстрел от РПГ: диаметр 9 см, длина 40 см.
                charge.transform.localScale = new Vector3(0.09f, 0.2f, 0.09f);
                charge.transform.localPosition = new Vector3(0f, -0.06f, 0.05f);
                Paint(charge, new Color(0.3f, 0.35f, 0.2f));
            }
            else
            {
                GameObject cam = Primitive(PrimitiveType.Sphere, "Camera", root.transform);
                cam.transform.localScale = Vector3.one * 0.1f;
                cam.transform.localPosition = new Vector3(0f, -0.07f, 0.1f);
                Paint(cam, new Color(0.1f, 0.1f, 0.12f));
            }
            return body.transform;
        }

        static Transform BuildStructureVisual(GameObject root, UnitDefinition def, Color color)
        {
            Vector3 f = def.footprint;
            if (BuildingModels.Has(def.key))
            {
                // Модель здания (штаб, казарма). Body в нуле: стройка растит его по высоте от земли.
                GameObject model = BuildingModels.Create(def.key, f, color);
                if (model != null)
                {
                    var modelBody = new GameObject("Body");
                    modelBody.transform.SetParent(root.transform, false);
                    model.transform.SetParent(modelBody.transform, false);
                    return modelBody.transform;
                }
            }

            GameObject body = Primitive(PrimitiveType.Cube, "Body", root.transform);
            body.transform.localScale = f;
            body.transform.localPosition = new Vector3(0f, f.y / 2f, 0f);
            Paint(body, new Color(0.55f, 0.55f, 0.5f));

            // Крыша в цвете игрока (дочерний объект корпуса — растёт вместе со стройкой).
            GameObject roof = Primitive(PrimitiveType.Cube, "Roof", body.transform);
            roof.transform.localScale = new Vector3(0.9f, 0.06f, 0.9f);
            roof.transform.localPosition = new Vector3(0f, 0.53f, 0f);
            Paint(roof, color);

            if (def.key == "hq")
            {
                GameObject mast = Primitive(PrimitiveType.Cylinder, "Antenna", body.transform);
                mast.transform.localScale = new Vector3(0.02f, 0.6f, 0.02f);
                mast.transform.localPosition = new Vector3(0.35f, 1.1f, 0.3f);
                Paint(mast, new Color(0.2f, 0.2f, 0.2f));
            }
            return body.transform;
        }

        static GameObject Primitive(PrimitiveType type, string name, Transform parent)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            Object.DestroyImmediate(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            return go;
        }

        static void Paint(GameObject go, Color color) =>
            go.GetComponent<Renderer>().sharedMaterial = Materials.Get(color);
    }
}
