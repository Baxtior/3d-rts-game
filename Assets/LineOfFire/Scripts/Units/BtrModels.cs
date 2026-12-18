using System.Collections.Generic;
using UnityEngine;

namespace LineOfFire.Units
{
    /// <summary>
    /// Модель БТР-80 ("BTR-80AK" by 42manako, CC-BY-NC-4.0, см. license.txt рядом с моделью).
    /// В файле башня, установка пулемётов и колёса — отдельные узлы. Из них при первом
    /// обращении собирается шаблон BTR → Hull → Turret → Gun → Muzzle, колёса — дети Hull,
    /// размер настоящий, смотрит вдоль +Z. Двигает его <see cref="TankAnimator"/>.
    /// Если модель не загрузилась, возвращается null и фабрика рисует БТР коробками.
    /// </summary>
    public static class BtrModels
    {
        const string ResourcePath = "Models/BTR80/scene";

        const float TeamTint = 0.35f;
        const float TeamTintBoost = 1.6f;

        static GameObject template;
        static Transform[] templateWheels;
        static bool loadAttempted;

        /// <summary>Модель БТР с аниматором, в оттенке цвета игрока.</summary>
        public static GameObject Create(Color teamColor)
        {
            if (!EnsureLoaded()) return null;
            GameObject model = Instantiate("BtrModel");
            TankModels.Tint(model, Color.Lerp(Color.white, teamColor * TeamTintBoost, TeamTint));
            var animator = model.AddComponent<TankAnimator>();
            // КПВТ: башня быстрая, пулемёт задирается высоко, отдача маленькая.
            animator.Configure(turretSpeed: 70f, gunSpeed: 30f, minElevation: -4f, maxElevation: 60f,
                               recoilDistance: 0.08f, hullKick: 0.3f, flashSize: 0.35f);
            animator.SetWheels(FindWheels(model.transform), WheelRadius);
            animator.WreckFactory = CreateWreck;
            return model;
        }

        /// <summary>Сгоревший остов: та же модель, почти чёрная, без анимации.</summary>
        public static GameObject CreateWreck(Quaternion turretLocalRotation, Quaternion gunLocalRotation)
        {
            if (!EnsureLoaded()) return null;
            GameObject model = Instantiate("BtrWreck");
            TankModels.Tint(model, new Color(0.07f, 0.065f, 0.06f), true);
            Transform turret = model.transform.Find("Hull/Turret");
            if (turret != null)
            {
                turret.localRotation = turretLocalRotation;
                Transform gun = turret.Find("Gun");
                if (gun != null) gun.localRotation = gunLocalRotation * Quaternion.Euler(4f, 0f, 0f);
            }
            // Сгорели шины: остов чуть осел.
            model.transform.Find("Hull").localPosition += Vector3.down * 0.15f;
            return model;
        }

        static float WheelRadius = 0.56f;

        static GameObject Instantiate(string name)
        {
            GameObject model = Object.Instantiate(template);
            model.name = name;
            model.SetActive(true);
            return model;
        }

        static Transform[] FindWheels(Transform root)
        {
            var hull = root.Find("Hull");
            var list = new List<Transform>();
            foreach (Transform c in hull)
                if (c.name.StartsWith("Wheel_")) list.Add(c);
            return list.ToArray();
        }

        static bool EnsureLoaded()
        {
            if (template != null) return true;
            if (loadAttempted) return false;
            loadAttempted = true;

            GameObject source = Resources.Load<GameObject>(ResourcePath);
            if (source == null)
            {
                Debug.LogWarning($"[Line of Fire] Модель БТР не найдена (Resources/{ResourcePath}). БТР будет коробками.");
                return false;
            }
            template = Build(source);
            return template != null;
        }

        static GameObject Build(GameObject source)
        {
            GameObject model = Object.Instantiate(source);
            model.transform.position = Vector3.zero;
            // Ради FPS: сетка упрощается, мелкие детали (болты, заклёпки) убираются.
            var (before, after) = LineOfFire.Core.MeshSimplifier.SimplifyHierarchy(model, 0.25f, 0.03f);
            Debug.Log($"[Line of Fire] БТР: треугольников {before} -> {after}");
            Transform turretNode = Find(model.transform, "turret");
            Transform mountNode = Find(model.transform, "mount");
            Transform weaponNode = Find(model.transform, "weapon");
            if (turretNode == null || mountNode == null || weaponNode == null)
            {
                Debug.LogWarning("[Line of Fire] В модели БТР нет башни или пулемёта. БТР будет коробками.");
                Object.Destroy(model);
                return null;
            }

            // Куда смотрит машина: ствол в покое направлен вперёд.
            Bounds weapon = MeshBounds(weaponNode);
            Bounds turret = MeshBounds(turretNode, recursive: false);
            Vector3 forward = weapon.center - turret.center;
            forward.y = 0f;
            model.transform.rotation = Quaternion.FromToRotation(forward.normalized, Vector3.forward) * model.transform.rotation;

            // Колёса по земле, центр машины в нуле.
            Bounds all = MeshBounds(model.transform);
            model.transform.position = new Vector3(-all.center.x, -all.min.y, -all.center.z);

            var root = new GameObject("BTR");
            var hull = new GameObject("Hull").transform;
            hull.SetParent(root.transform, false);
            model.transform.SetParent(hull, true);
            model.name = "Model";

            // Башня вращается вокруг вертикали через центр погона.
            turret = MeshBounds(turretNode, recursive: false);
            var turretPivot = new GameObject("Turret").transform;
            turretPivot.SetParent(hull, false);
            turretPivot.localPosition = new Vector3(turret.center.x, turret.min.y, turret.center.z);
            turretNode.SetParent(turretPivot, true);

            // Пулемёты качаются вокруг цапф у казённой части.
            weapon = MeshBounds(weaponNode);
            var gunPivot = new GameObject("Gun").transform;
            gunPivot.SetParent(turretPivot, false);
            gunPivot.position = new Vector3(weapon.center.x, weapon.center.y, weapon.min.z + 0.2f);
            mountNode.SetParent(gunPivot, true);
            var muzzle = new GameObject("Muzzle").transform;
            muzzle.SetParent(gunPivot, false);
            muzzle.position = new Vector3(weapon.center.x, weapon.center.y, weapon.max.z);

            // Колёса: узлы wheel* (диск, в нём шина) крутятся вокруг своей оси.
            var wheelNodes = new List<Transform>();
            foreach (var t in model.GetComponentsInChildren<Transform>(true))
                if (t.name.StartsWith("wheel") && !t.name.Contains("_")) wheelNodes.Add(t);
            int i = 0;
            float radius = 0f;
            foreach (var w in wheelNodes)
            {
                Bounds b = MeshBounds(w);
                radius = Mathf.Max(radius, b.extents.y);
                var pivot = new GameObject("Wheel_" + i++).transform;
                pivot.SetParent(hull, false);
                pivot.position = b.center;
                w.SetParent(pivot, true);
            }
            if (radius > 0.1f) WheelRadius = radius;

            var holder = new GameObject("[BtrTemplate]");
            holder.SetActive(false);
            if (Application.isPlaying) Object.DontDestroyOnLoad(holder);
            else holder.hideFlags = HideFlags.HideAndDontSave;
            root.transform.SetParent(holder.transform, false);
            return root;
        }

        static Bounds MeshBounds(Transform t, bool recursive = true)
        {
            var renderers = recursive ? t.GetComponentsInChildren<Renderer>(true)
                                      : CollectDirect(t);
            Bounds b = new Bounds(t.position, Vector3.zero);
            bool any = false;
            foreach (var r in renderers)
            {
                if (!any) { b = r.bounds; any = true; }
                else b.Encapsulate(r.bounds);
            }
            return b;
        }

        /// <summary>Меш самого узла (у glTF он лежит в дочернем узле "имя_материал"), без вложенных деталей.</summary>
        static Renderer[] CollectDirect(Transform t)
        {
            var list = new List<Renderer>();
            var own = t.GetComponent<Renderer>();
            if (own != null) list.Add(own);
            foreach (Transform c in t)
            {
                var r = c.GetComponent<Renderer>();
                if (r != null && c.childCount == 0) list.Add(r);
            }
            return list.ToArray();
        }

        static Transform Find(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform c in t)
            {
                var f = Find(c, name);
                if (f != null) return f;
            }
            return null;
        }
    }
}
