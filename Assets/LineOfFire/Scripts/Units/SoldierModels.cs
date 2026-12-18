using System.Collections.Generic;
using UnityEngine;

namespace LineOfFire.Units
{
    /// <summary>
    /// Модели солдат вместо капсул. Берутся из Resources/Models/Soldiers/scene.gltf
    /// ("3 soldier low poly (outdated)" by buh, CC-BY-4.0, см. license.txt рядом с моделью).
    ///
    /// В файле три бойца со скелетом, но без готовых анимаций. Из файла делаются три шаблона
    /// (по одному бойцу в каждом). Для каждого собирается Humanoid-аватар, поэтому на них
    /// ложатся анимации Mixamo из Resources/Animations/Soldier; их проигрывает <see cref="SoldierAnimator"/>.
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

            // Ради FPS: бойцов на поле много, сетка упрощается (веса костей сохраняются).
            var (before, after) = LineOfFire.Core.MeshSimplifier.SimplifyHierarchy(instance, 0.15f, 0.02f);
            Debug.Log($"[Line of Fire] Боец {index}: треугольников {before} -> {after}");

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

            // Лёжа и ползком боец выходит за габариты позы покоя: расширяем, чтобы его не отсекала камера.
            foreach (var r in renderers)
            {
                Bounds lb = r.localBounds;
                lb.extents *= 2f;
                r.localBounds = lb;
            }

            var animator = template.AddComponent<Animator>();
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.CullCompletely;
            animator.avatar = BuildAvatar(template);
            return template;
        }

        // ---------- Humanoid-аватар ----------

        /// <summary>
        /// Кости модели "3 soldier low poly" называются Bone.NNN_&lt;имя бойца&gt;. Сопоставление с
        /// человеческим скелетом Unity; левую и правую сторону определяем по положению кости.
        /// Пары: (кость A, кость B), какая из них левая — решает BuildAvatar.
        /// </summary>
        static readonly (string human, string bone)[] CenterBones =
        {
            ("Hips", "Bone_"), ("Spine", "Bone.002_"), ("Chest", "Bone.003_"),
            ("Neck", "Bone.004_"), ("Head", "Bone.005_"),
        };

        static readonly (string human, string a, string b)[] SideBones =
        {
            ("Shoulder", "Bone.006_", "Bone.035_"),
            ("UpperArm", "Bone.013_", "Bone.036_"),
            ("LowerArm", "Bone.014_", "Bone.037_"),
            ("Hand", "Bone.015_", "Bone.038_"),
            ("UpperLeg", "Bone.007_", "Bone.010_"),
            ("LowerLeg", "Bone.008_", "Bone.011_"),
            ("Foot", "Bone.009_", "Bone.012_"),
        };

        static Avatar BuildAvatar(GameObject template)
        {
            Transform root = template.transform;

            // Имена в скелете аватара должны быть уникальны.
            var names = new HashSet<string>();
            var all = root.GetComponentsInChildren<Transform>(true);
            foreach (var t in all)
            {
                string n = t.name;
                for (int i = 1; !names.Add(n); i++) n = t.name + "#" + i;
                t.name = n;
            }

            var human = new List<HumanBone>();
            void Map(string humanName, Transform t)
            {
                if (t == null) return;
                var hb = new HumanBone { humanName = humanName, boneName = t.name };
                hb.limit.useDefaultValues = true;
                human.Add(hb);
            }

            foreach (var (h, bone) in CenterBones) Map(h, FindPrefix(root, bone));
            foreach (var (h, a, b) in SideBones)
            {
                Transform ta = FindPrefix(root, a), tb = FindPrefix(root, b);
                if (ta == null || tb == null) continue;
                // Модель смотрит вдоль +Z шаблона: слева отрицательный X.
                bool aIsLeft = root.InverseTransformPoint(ta.position).x < root.InverseTransformPoint(tb.position).x;
                Map("Left " + h, aIsLeft ? ta : tb);
                Map("Right " + h, aIsLeft ? tb : ta);
            }
            // Названия в HumanTrait: "LeftUpperArm", а не "Left UpperArm".
            for (int i = 0; i < human.Count; i++)
            {
                var hb = human[i];
                hb.humanName = HumanTraitName(hb.humanName);
                human[i] = hb;
            }

            var skeleton = new List<SkeletonBone>();
            foreach (var t in all)
                skeleton.Add(new SkeletonBone
                {
                    name = t.name,
                    position = t.localPosition,
                    rotation = t.localRotation,
                    scale = t.localScale,
                });

            var desc = new HumanDescription
            {
                human = human.ToArray(),
                skeleton = skeleton.ToArray(),
                upperArmTwist = 0.5f, lowerArmTwist = 0.5f,
                upperLegTwist = 0.5f, lowerLegTwist = 0.5f,
                armStretch = 0.05f, legStretch = 0.05f,
                feetSpacing = 0f,
                hasTranslationDoF = false,
            };
            Avatar avatar = AvatarBuilder.BuildHumanAvatar(template, desc);
            avatar.name = template.name + "_Avatar";
            if (!avatar.isValid || !avatar.isHuman)
                Debug.LogWarning($"[Line of Fire] Не удалось собрать скелет для анимаций бойца {template.name}.");
            return avatar;
        }

        static string HumanTraitName(string spaced)
        {
            string compact = spaced.Replace(" ", "");
            foreach (string n in HumanTrait.BoneName)
                if (n.Replace(" ", "") == compact) return n;
            return spaced;
        }

        static Transform FindPrefix(Transform t, string prefix)
        {
            if (t.name.StartsWith(prefix)) return t;
            foreach (Transform c in t)
            {
                var f = FindPrefix(c, prefix);
                if (f != null) return f;
            }
            return null;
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
