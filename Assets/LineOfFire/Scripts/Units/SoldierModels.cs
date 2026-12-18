using System.Collections.Generic;
using UnityEngine;

namespace LineOfFire.Units
{
    /// <summary>
    /// Модели солдат вместо капсул. Берутся из Resources/Models/Soldiers/scene.gltf
    /// ("3 soldier low poly (outdated)" by buh, CC-BY-4.0, см. license.txt рядом с моделью).
    ///
    /// В файле три бойца со скелетом, но без готовых анимаций. Из файла делаются три шаблона
    /// (по одному бойцу в каждом), копии шаблонов двигает <see cref="SoldierAnimator"/>.
    /// Если модель не загрузилась (нет пакета glTFast), возвращается null и фабрика рисует капсулу.
    /// </summary>
    public static class SoldierModels
    {
        const string ResourcePath = "Models/Soldiers/scene";

        /// <summary>Насколько форма окрашивается в цвет игрока (0 — не окрашивается, 1 — целиком).</summary>
        const float TeamTint = 0.6f;
        /// <summary>Яркость оттенка: камуфляж тёмный, простое умножение на цвет только затемняет его.</summary>
        const float TeamTintBoost = 2f;

        static readonly int BaseColorId = Shader.PropertyToID("baseColorFactor");

        static List<GameObject> templates;
        static bool loadAttempted;
        static int nextVariant;

        public static int VariantCount => EnsureLoaded() ? templates.Count : 0;

        /// <summary>
        /// Новая модель бойца ростом <paramref name="height"/> м: ноги в (0,0,0), смотрит вдоль +Z,
        /// форма с оттенком <paramref name="teamColor"/>. variant &lt; 0 — бойцы чередуются по очереди.
        /// </summary>
        public static GameObject Create(float height, Color teamColor, int variant = -1)
        {
            if (!EnsureLoaded()) return null;
            if (variant < 0) variant = nextVariant++;
            GameObject template = templates[Mathf.Abs(variant) % templates.Count];

            GameObject model = Object.Instantiate(template);
            model.name = "SoldierModel";
            model.transform.localScale = Vector3.one * height;
            Tint(model, teamColor);
            model.SetActive(true);
            model.AddComponent<SoldierAnimator>();
            return model;
        }

        static void Tint(GameObject model, Color teamColor)
        {
            var block = new MaterialPropertyBlock();
            foreach (var r in model.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null || !mats[i].HasProperty(BaseColorId)) continue;
                    Color baseColor = mats[i].GetColor(BaseColorId);
                    r.GetPropertyBlock(block, i);
                    block.SetColor(BaseColorId, baseColor * Color.Lerp(Color.white, teamColor * TeamTintBoost, TeamTint));
                    r.SetPropertyBlock(block, i);
                }
            }
        }

        static bool EnsureLoaded()
        {
            if (templates != null) return templates.Count > 0;
            if (loadAttempted) return false;
            loadAttempted = true;
            templates = new List<GameObject>();

            GameObject source = Resources.Load<GameObject>(ResourcePath);
            if (source == null)
            {
                Debug.LogWarning($"[Line of Fire] Модель солдат не найдена (Resources/{ResourcePath}). Пехота будет капсулами.");
                return false;
            }

            var holder = new GameObject("[SoldierTemplates]");
            holder.SetActive(false);
            if (Application.isPlaying) Object.DontDestroyOnLoad(holder);
            else holder.hideFlags = HideFlags.HideAndDontSave;

            // Сколько бойцов в файле: ветки под узлом "Root", в которых есть меши.
            int count = CountSoldiers(source);
            for (int i = 0; i < count; i++)
            {
                GameObject t = BuildTemplate(source, i, holder.transform);
                if (t != null) templates.Add(t);
            }

            if (templates.Count == 0)
                Debug.LogWarning("[Line of Fire] В модели солдат не нашлось мешей. Пехота будет капсулами.");
            return templates.Count > 0;
        }

        static List<Transform> SoldierBranches(GameObject go)
        {
            var result = new List<Transform>();
            Transform root = FindByName(go.transform, "Root");
            if (root == null) root = go.transform;
            foreach (Transform child in root)
                if (child.GetComponentInChildren<SkinnedMeshRenderer>(true) != null) result.Add(child);
            return result;
        }

        static int CountSoldiers(GameObject source)
        {
            var tmp = Object.Instantiate(source);
            int n = SoldierBranches(tmp).Count;
            DestroyNow(tmp);
            return n;
        }

        /// <summary>Шаблон с одним бойцом: Soldier_i → Pivot (рост 1, ноги в нуле) → копия файла без остальных бойцов.</summary>
        static GameObject BuildTemplate(GameObject source, int index, Transform holder)
        {
            GameObject instance = Object.Instantiate(source);
            // Поворот корня не трогаем: в нём перевод осей модели (Z вверх -> Y вверх).
            instance.transform.position = Vector3.zero;

            var branches = SoldierBranches(instance);
            if (index >= branches.Count) { DestroyNow(instance); return null; }
            for (int i = 0; i < branches.Count; i++)
                if (i != index) DestroyNow(branches[i].gameObject);

            var renderers = instance.GetComponentsInChildren<SkinnedMeshRenderer>(true);
            Bounds bounds = renderers[0].bounds;
            foreach (var r in renderers)
            {
                bounds.Encapsulate(r.bounds);
                r.updateWhenOffscreen = false;
            }

            var template = new GameObject($"Soldier_{index}");
            template.transform.SetParent(holder, false);
            var pivot = new GameObject("Pivot").transform;
            pivot.SetParent(template.transform, false);
            instance.transform.SetParent(pivot, true);
            instance.name = "Model";

            float h = bounds.size.y > 0.01f ? bounds.size.y : 1f;
            pivot.localScale = Vector3.one / h;
            pivot.localPosition = new Vector3(-bounds.center.x, -bounds.min.y, -bounds.center.z) / h;
            return template;
        }

        public static Transform FindByName(Transform t, string name)
        {
            if (t.name == name) return t;
            foreach (Transform c in t)
            {
                var f = FindByName(c, name);
                if (f != null) return f;
            }
            return null;
        }

        static void DestroyNow(GameObject go)
        {
            // Destroy в игре отложен до конца кадра, а объект нужно убрать до подсчёта габаритов.
            go.SetActive(false);
            go.transform.SetParent(null);
            if (Application.isPlaying) Object.Destroy(go);
            else Object.DestroyImmediate(go);
        }
    }
}
