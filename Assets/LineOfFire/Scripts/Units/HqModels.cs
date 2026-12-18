using UnityEngine;

namespace LineOfFire.Units
{
    /// <summary>
    /// Модель штаба ("Futuristic Building" by 3DHaupt, CC-BY-NC-4.0, см. license.txt рядом с моделью).
    /// Здание вписывается в площадь штаба (footprint) с сохранением пропорций, стоит на земле,
    /// центр в нуле. Оттенок цвета игрока лёгкий. Нет модели — фабрика рисует штаб коробкой.
    /// </summary>
    public static class HqModels
    {
        const string ResourcePath = "Models/HQ/scene";
        const float TeamTint = 0.3f;
        const float TeamTintBoost = 1.6f;

        static GameObject template;
        static Vector3 templateSize;
        static bool loadAttempted;

        /// <summary>Модель штаба, вписанная в площадь <paramref name="footprint"/> (x — ширина, z — глубина).</summary>
        public static GameObject Create(Vector3 footprint, Color teamColor)
        {
            if (!EnsureLoaded()) return null;
            GameObject model = Object.Instantiate(template);
            model.name = "HqModel";

            // Растягиваем одинаково по всем осям, чтобы поместиться в площадь.
            float scale = Mathf.Min(footprint.x / templateSize.x, footprint.z / templateSize.z);
            model.transform.localScale = Vector3.one * scale;
            model.SetActive(true);
            TankModels.Tint(model, Color.Lerp(Color.white, teamColor * TeamTintBoost, TeamTint));
            return model;
        }

        static bool EnsureLoaded()
        {
            if (template != null) return true;
            if (loadAttempted) return false;
            loadAttempted = true;

            GameObject source = Resources.Load<GameObject>(ResourcePath);
            if (source == null)
            {
                Debug.LogWarning($"[Line of Fire] Модель штаба не найдена (Resources/{ResourcePath}). Штаб будет коробкой.");
                return false;
            }

            GameObject model = Object.Instantiate(source);
            model.transform.position = Vector3.zero;
            // Белая площадка под зданием (самый большой плоский меш) не нужна: на карте своя земля.
            RemoveBasePlate(model);
            Bounds b = Bounds(model);
            // Длинной стороной поперёк: площадь штаба шире, чем глубже.
            if (b.size.z > b.size.x)
            {
                model.transform.rotation = Quaternion.Euler(0f, 90f, 0f) * model.transform.rotation;
                b = Bounds(model);
            }
            float s = 1f / Mathf.Max(b.size.x, b.size.z);
            var root = new GameObject("HQ");
            var pivot = new GameObject("Pivot").transform;
            pivot.SetParent(root.transform, false);
            pivot.localScale = Vector3.one * s;
            pivot.localPosition = new Vector3(-b.center.x, -b.min.y, -b.center.z) * s;
            model.transform.SetParent(pivot, false);
            model.name = "Model";
            templateSize = b.size * s;

            var holder = new GameObject("[HqTemplate]");
            holder.SetActive(false);
            if (Application.isPlaying) Object.DontDestroyOnLoad(holder);
            else holder.hideFlags = HideFlags.HideAndDontSave;
            root.transform.SetParent(holder.transform, false);
            template = root;
            return true;
        }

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
            // Только если площадка заметно шире самого здания.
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
