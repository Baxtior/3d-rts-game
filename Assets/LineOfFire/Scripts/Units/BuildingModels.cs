using System.Collections.Generic;
using UnityEngine;

namespace LineOfFire.Units
{
    /// <summary>
    /// Модели зданий вместо коробок (лицензии — license.txt рядом с моделями и README):
    /// штаб — здание Military_Outpost из "GAME READY MILITARY BASE ASSET PACK" by Oxygen3D (CC-BY-4.0),
    /// завод — гараж Garage из того же набора Oxygen3D,
    /// казарма — "Military Style Building (with animations)" by TampaJoey (CC-BY-4.0).
    /// Здание ставится длинной стороной поперёк, на землю, центром в ноль. Модель в метрах (realSize)
    /// остаётся в своём реальном размере, остальные вписываются в площадь постройки (footprint)
    /// с сохранением пропорций. Оттенок цвета игрока лёгкий.
    /// Нет модели — возвращается null и фабрика рисует коробку.
    /// </summary>
    public static class BuildingModels
    {
        const float TeamTint = 0.3f;
        const float TeamTintBoost = 1.6f;

        struct Spec
        {
            public string path;
            public bool removeBasePlate; // убрать площадку под зданием
            public string node;          // взять из набора только этот объект
            public bool realSize;        // модель в метрах: не растягивать под footprint
        }

        static readonly Dictionary<string, Spec> Specs = new Dictionary<string, Spec>
        {
            { "hq", new Spec { path = "Models/MilitaryBase/scene", node = "Military_Outpost_1", realSize = true } },
            { "barracks", new Spec { path = "Models/Barracks/scene", removeBasePlate = false } },
            { "factory", new Spec { path = "Models/MilitaryBase/scene", node = "Garage", realSize = true } },
        };

        class Template
        {
            public GameObject root;
            public Vector3 size;
            public float realScale; // масштаб, возвращающий модель к её размеру в метрах
            public bool realSize;
        }

        static readonly Dictionary<string, Template> templates = new Dictionary<string, Template>();

        public static bool Has(string key) => Specs.ContainsKey(key);

        /// <summary>Модель здания <paramref name="key"/>, вписанная в площадь <paramref name="footprint"/> (x — ширина, z — глубина).</summary>
        public static GameObject Create(string key, Vector3 footprint, Color teamColor)
        {
            Template t = Load(key);
            if (t == null) return null;
            GameObject model = Object.Instantiate(t.root);
            model.name = key + "Model";
            // Растягиваем одинаково по всем осям, чтобы поместиться в площадь.
            float scale = t.realSize ? t.realScale : Mathf.Min(footprint.x / t.size.x, footprint.z / t.size.z);
            model.transform.localScale = Vector3.one * scale;
            model.SetActive(true);
            TankModels.Tint(model, Color.Lerp(Color.white, teamColor * TeamTintBoost, TeamTint));
            return model;
        }

        static Template Load(string key)
        {
            if (templates.TryGetValue(key, out Template cached)) return cached;
            templates[key] = null;
            if (!Specs.TryGetValue(key, out Spec spec)) return null;

            GameObject source = Resources.Load<GameObject>(spec.path);
            if (source == null)
            {
                Debug.LogWarning($"[Line of Fire] Модель здания не найдена (Resources/{spec.path}). Будет коробка.");
                return null;
            }

            GameObject model = Object.Instantiate(source);
            model.transform.position = Vector3.zero;
            // Анимации дверей и т. п. в игре не нужны.
            foreach (var anim in model.GetComponentsInChildren<Animation>(true)) Object.Destroy(anim);
            foreach (var anim in model.GetComponentsInChildren<Animator>(true)) Object.Destroy(anim);
            if (spec.node != null && !KeepOnly(model, spec.node))
            {
                Debug.LogWarning($"[Line of Fire] В модели {spec.path} нет объекта {spec.node}. Будет коробка.");
                Object.Destroy(model);
                return null;
            }
            if (spec.removeBasePlate) RemoveBasePlate(model);

            Bounds b = Bounds(model);
            if (b.size.z > b.size.x)
            {
                model.transform.rotation = Quaternion.Euler(0f, 90f, 0f) * model.transform.rotation;
                b = Bounds(model);
            }
            float s = 1f / Mathf.Max(b.size.x, b.size.z);
            var root = new GameObject(key);
            var pivot = new GameObject("Pivot").transform;
            pivot.SetParent(root.transform, false);
            pivot.localScale = Vector3.one * s;
            pivot.localPosition = new Vector3(-b.center.x, -b.min.y, -b.center.z) * s;
            model.transform.SetParent(pivot, false);
            model.name = "Model";

            var holder = new GameObject($"[{key}Template]");
            holder.SetActive(false);
            if (Application.isPlaying) Object.DontDestroyOnLoad(holder);
            else holder.hideFlags = HideFlags.HideAndDontSave;
            root.transform.SetParent(holder.transform, false);

            var t = new Template { root = root, size = b.size * s, realScale = 1f / s, realSize = spec.realSize };
            templates[key] = t;
            return t;
        }

        /// <summary>Оставляет из набора только объект <paramref name="node"/>, остальные выключает и удаляет.</summary>
        static bool KeepOnly(GameObject model, string node)
        {
            Transform keep = null;
            foreach (var t in model.GetComponentsInChildren<Transform>(true))
                if (t.name == node) { keep = t; break; }
            if (keep == null) return false;
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            {
                if (r.transform.IsChildOf(keep)) continue;
                r.gameObject.SetActive(false);
                Object.Destroy(r.gameObject);
            }
            return true;
        }

        /// <summary>Убирает самый большой плоский меш, если он заметно шире здания (площадка под моделью).</summary>
        static void RemoveBasePlate(GameObject model)
        {
            Renderer plate = null;
            float bestArea = 0f;
            foreach (var r in model.GetComponentsInChildren<Renderer>(true))
            {
                Vector3 size = r.bounds.size;
                float area = size.x * size.z;
                if (size.y < 0.1f * Mathf.Max(size.x, size.z) && area > bestArea) { bestArea = area; plate = r; }
            }
            Bounds all = Bounds(model);
            if (plate != null && bestArea > 0.8f * all.size.x * all.size.z)
            {
                plate.gameObject.SetActive(false);
                plate.transform.SetParent(null);
                if (Application.isPlaying) Object.Destroy(plate.gameObject);
                else Object.DestroyImmediate(plate.gameObject);
            }
        }

        static Bounds Bounds(GameObject go)
        {
            var renderers = go.GetComponentsInChildren<Renderer>(false);
            Bounds b = renderers.Length > 0 ? renderers[0].bounds : new Bounds();
            foreach (var r in renderers) b.Encapsulate(r.bounds);
            return b;
        }
    }
}
