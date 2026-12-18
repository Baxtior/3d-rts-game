using System.Collections.Generic;
using UnityEngine;

namespace LineOfFire.Units
{
    /// <summary>
    /// Модели солдат вместо капсул. Берутся из Resources/Models/Soldiers/scene.gltf
    /// ("3 soldier low poly (outdated)" by buh, CC-BY-4.0, см. license.txt рядом с моделью).
    ///
    /// В файле три бойца с костями, но без анимаций, поэтому при первом обращении
    /// каждый боец "запекается" в обычные меши (MeshRenderer): так их проще прятать туманом войны,
    /// они дешевле в отрисовке и одинаковые меши рисуются инстансингом.
    /// Если модель не загрузилась (нет пакета glTFast), возвращается null и фабрика рисует капсулу.
    /// </summary>
    public static class SoldierModels
    {
        const string ResourcePath = "Models/Soldiers/scene";

        /// <summary>Поворот модели вокруг вертикали, чтобы боец смотрел вдоль +Z (вперёд у юнита).</summary>
        const float YawOffset = 0f;

        static List<GameObject> templates;
        static bool loadAttempted;
        static int nextVariant;

        public static int VariantCount => EnsureLoaded() ? templates.Count : 0;

        /// <summary>
        /// Новая модель бойца ростом <paramref name="height"/> м: ноги в (0,0,0), смотрит вдоль +Z.
        /// variant &lt; 0 — бойцы чередуются по очереди.
        /// </summary>
        public static GameObject Create(float height, int variant = -1)
        {
            if (!EnsureLoaded()) return null;
            if (variant < 0) variant = nextVariant++;
            GameObject template = templates[Mathf.Abs(variant) % templates.Count];

            GameObject model = Object.Instantiate(template);
            model.name = "SoldierModel";
            model.transform.localScale = Vector3.one * height;
            model.SetActive(true);
            return model;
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

            GameObject instance = Object.Instantiate(source);
            // Поворот корня не трогаем: в нём перевод осей модели (Z вверх -> Y вверх).
            instance.transform.position = Vector3.zero;

            // Каждый боец — отдельная ветка с собственными SkinnedMeshRenderer.
            // Группируем меши по ближайшему общему предку уровня "боец" (потомок узла Root).
            var groups = new Dictionary<Transform, List<SkinnedMeshRenderer>>();
            foreach (var smr in instance.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            {
                Transform soldier = FindSoldierRoot(smr.transform, instance.transform);
                if (!groups.TryGetValue(soldier, out var list)) groups[soldier] = list = new List<SkinnedMeshRenderer>();
                list.Add(smr);
            }

            foreach (var pair in groups)
                templates.Add(BakeSoldier(pair.Value, holder.transform, templates.Count));

            if (Application.isPlaying) Object.Destroy(instance);
            else Object.DestroyImmediate(instance);

            if (templates.Count == 0)
                Debug.LogWarning("[Line of Fire] В модели солдат не нашлось мешей. Пехота будет капсулами.");
            return templates.Count > 0;
        }

        /// <summary>Узел-боец: потомок узла "Root" (у моделей со Sketchfab) или самый верхний узел под корнем.</summary>
        static Transform FindSoldierRoot(Transform t, Transform top)
        {
            Transform prev = t;
            for (Transform p = t.parent; p != null && p != top; p = p.parent)
            {
                if (p.name == "Root") return prev;
                prev = p;
            }
            return prev;
        }

        static GameObject BakeSoldier(List<SkinnedMeshRenderer> parts, Transform holder, int index)
        {
            var template = new GameObject($"Soldier_{index}");
            template.transform.SetParent(holder, false);
            var pivot = new GameObject("Pivot").transform;
            pivot.SetParent(template.transform, false);

            bool hasBounds = false;
            Bounds bounds = default;
            foreach (var smr in parts)
            {
                var mesh = new Mesh { name = smr.sharedMesh != null ? smr.sharedMesh.name + "_baked" : "soldier_baked" };
                smr.BakeMesh(mesh, true);
                // Запечённые вершины заданы относительно узла SkinnedMeshRenderer (уже со скейлом).
                // Переводим их в координаты модели целиком, чтобы части не зависели от иерархии.
                Matrix4x4 toModel = Matrix4x4.TRS(smr.transform.position, smr.transform.rotation, Vector3.one);
                var vertices = mesh.vertices;
                for (int i = 0; i < vertices.Length; i++) vertices[i] = toModel.MultiplyPoint3x4(vertices[i]);
                mesh.vertices = vertices;
                var normals = mesh.normals;
                if (normals.Length == vertices.Length)
                {
                    for (int i = 0; i < normals.Length; i++) normals[i] = toModel.MultiplyVector(normals[i]);
                    mesh.normals = normals;
                }
                var tangents = mesh.tangents;
                if (tangents.Length == vertices.Length)
                {
                    for (int i = 0; i < tangents.Length; i++)
                    {
                        Vector3 t = toModel.MultiplyVector(tangents[i]);
                        tangents[i] = new Vector4(t.x, t.y, t.z, tangents[i].w);
                    }
                    mesh.tangents = tangents;
                }
                mesh.RecalculateBounds();

                var part = new GameObject(smr.name);
                part.transform.SetParent(pivot, false);
                part.AddComponent<MeshFilter>().sharedMesh = mesh;
                var mr = part.AddComponent<MeshRenderer>();
                mr.sharedMaterials = smr.sharedMaterials;
                foreach (var m in mr.sharedMaterials)
                    if (m != null) m.enableInstancing = true;

                if (!hasBounds) { bounds = mesh.bounds; hasBounds = true; }
                else bounds.Encapsulate(mesh.bounds);
            }

            // Нормируем: рост 1 (дальше масштабируется до роста юнита), ноги в нуле, центр по X/Z в нуле.
            float h = hasBounds && bounds.size.y > 0.01f ? bounds.size.y : 1f;
            pivot.localScale = Vector3.one / h;
            pivot.localPosition = new Vector3(-bounds.center.x, -bounds.min.y, -bounds.center.z) / h;
            // Разворот применяем к pivot, а не к шаблону: копии шаблона потом ставят со своим поворотом.
            Quaternion yaw = Quaternion.Euler(0f, YawOffset, 0f);
            pivot.localPosition = yaw * pivot.localPosition;
            pivot.localRotation = yaw;
            return template;
        }
    }
}
