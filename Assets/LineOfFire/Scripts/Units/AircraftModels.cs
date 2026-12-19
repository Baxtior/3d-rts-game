using LineOfFire.Core;
using UnityEngine;

namespace LineOfFire.Units
{
    /// <summary>
    /// Модель самолёта F-15E ("F-15E Strike Eagle - Fighter Jet - Free" by bohmerang, CC-BY-NC-SA-4.0).
    /// При первом обращении собирается шаблон: шасси убраны, сетка упрощена ради FPS, нос вдоль +Z,
    /// реальный размер (длина 19,4 м), центр в нуле. Если модель не загрузилась, возвращается null.
    /// </summary>
    public static class AircraftModels
    {
        const string ResourcePath = "Models/F15/scene";
        const float RealLength = 19.43f; // F-15E: длина 19,43 м, размах 13,05 м

        static GameObject template;
        static bool loadAttempted;

        public static GameObject Create()
        {
            if (!EnsureLoaded()) return null;
            GameObject model = Object.Instantiate(template);
            model.name = "F15";
            model.SetActive(true);
            return model;
        }

        static bool EnsureLoaded()
        {
            if (template != null) return true;
            if (loadAttempted) return false;
            loadAttempted = true;

            var source = Resources.Load<GameObject>(ResourcePath);
            if (source == null)
            {
                Debug.LogWarning($"[Line of Fire] Модель самолёта не найдена (Resources/{ResourcePath}).");
                return false;
            }

            GameObject model = Object.Instantiate(source);
            model.transform.position = Vector3.zero;
            Transform canopy = null;
            var gear = new System.Collections.Generic.List<GameObject>();
            foreach (Transform t in model.GetComponentsInChildren<Transform>(true))
            {
                // В полёте шасси убраны: выпущенные стойки и их фары не нужны.
                if (t.name.StartsWith("F-15E-landingOn")) gear.Add(t.gameObject);
                if (t.name.StartsWith("F-15E-canopy")) canopy = t;
            }
            foreach (GameObject g in gear) Object.DestroyImmediate(g);

            // Ради FPS: 42 тыс. треугольников -> несколько тысяч, мелочь (заклёпки, антенны) отбрасывается.
            var (before, after) = MeshSimplifier.SimplifyHierarchy(model, 0.2f, 0.3f);
            Debug.Log($"[Line of Fire] Самолёт: треугольников {before} -> {after}");

            Bounds all = RendererBounds(model.transform);
            if (all.size == Vector3.zero || canopy == null)
            {
                Object.Destroy(model);
                return false;
            }
            Bounds cabin = RendererBounds(canopy);

            // Длинная горизонтальная ось — фюзеляж; нос там, куда сдвинут фонарь кабины.
            bool alongX = all.size.x >= all.size.z;
            Vector3 axis = alongX ? Vector3.right : Vector3.forward;
            float side = Mathf.Sign(Vector3.Dot(cabin.center - all.center, axis));
            Vector3 nose = axis * side;
            float length = alongX ? all.size.x : all.size.z;

            template = new GameObject("AircraftTemplate");
            template.SetActive(false);
            if (Application.isPlaying) Object.DontDestroyOnLoad(template);
            model.transform.SetParent(template.transform, false);
            model.transform.localPosition -= all.center;
            template.transform.rotation = Quaternion.FromToRotation(nose, Vector3.forward);
            template.transform.localScale = Vector3.one * (RealLength / length);

            // Корень шаблона с нулевым поворотом: поворот и масштаб уходят во вложенный узел.
            var root = new GameObject("Aircraft");
            root.SetActive(false);
            if (Application.isPlaying) Object.DontDestroyOnLoad(root);
            template.transform.SetParent(root.transform, true);
            template.SetActive(true);
            template = root;
            return true;
        }

        static Bounds RendererBounds(Transform root)
        {
            Bounds b = default;
            bool any = false;
            foreach (Renderer r in root.GetComponentsInChildren<Renderer>())
            {
                if (!any) { b = r.bounds; any = true; }
                else b.Encapsulate(r.bounds);
            }
            return b;
        }
    }
}
