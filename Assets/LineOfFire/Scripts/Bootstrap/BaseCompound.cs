using System.Collections.Generic;
using LineOfFire.Combat;
using UnityEngine;

namespace LineOfFire.Bootstrap
{
    /// <summary>
    /// Военная база вокруг штаба из "GAME READY MILITARY BASE ASSET PACK" by Oxygen3D (CC-BY-4.0):
    /// забор, ворота, вышки, второй КПП, навес-стоянка, трансформатор, фонари, бочки, ящики, бетонная площадка.
    /// Набор в метрах и ставится в реальном размере. Его командный пункт Military_Outpost_1 — это сам штаб
    /// (юнит, см. BuildingModels), поэтому база выравнивается так, чтобы её КПП совпал со штабом.
    /// Гараж из набора — модель завода, а танк из набора не нужен: оба в базу не попадают.
    /// Строится до расчёта навигационной сетки, чтобы забор и здания стали препятствиями и укрытиями.
    /// </summary>
    public static class BaseCompound
    {
        const string ModelPath = "Models/MilitaryBase/scene";
        const string HqNode = "Military_Outpost_1";
        // Створки ворот убраны: ворота открыты, через них ходят юниты.
        static readonly string[] Skip = { HqNode, "Garage", "Tank", "Gate_2", "Gate_3", "Gate_5", "Gate_6" };

        /// <summary>Ставит базу так, чтобы её КПП стоял в <paramref name="hqPosition"/>, лицом штаба в <paramref name="hqForward"/>.</summary>
        public static GameObject Build(Transform parent, Vector3 hqPosition, Vector3 hqForward, List<CoverObject> covers)
        {
            GameObject source = Resources.Load<GameObject>(ModelPath);
            if (source == null)
            {
                Debug.LogWarning($"[Line of Fire] Набор военной базы не найден (Resources/{ModelPath}).");
                return null;
            }

            GameObject model = Object.Instantiate(source);
            model.name = "MilitaryBase";
            model.transform.position = Vector3.zero; // поворот корня из glTF не трогаем

            Transform hq = Find(model.transform, HqNode);
            if (hq == null)
            {
                Object.Destroy(model);
                return null;
            }
            Bounds hqBounds = RendererBounds(hq);

            // Поворот такой, чтобы ограда базы оказалась позади штаба, а дорога через ворота шла от него вперёд.
            Quaternion rotation = Quaternion.LookRotation(hqForward) * Quaternion.Euler(0f, -90f, 0f);
            var root = new GameObject("MilitaryBase");
            root.transform.SetParent(parent, false);
            root.transform.SetPositionAndRotation(
                hqPosition - rotation * new Vector3(hqBounds.center.x, hqBounds.min.y, hqBounds.center.z), rotation);
            model.transform.SetParent(root.transform, false); // локальная поза модели = её поза в мире до переноса

            foreach (string name in Skip)
            {
                Transform t = Find(model.transform, name);
                if (t == null) continue;
                t.gameObject.SetActive(false);
                Object.Destroy(t.gameObject);
            }

            foreach (var anim in model.GetComponentsInChildren<Animation>(true)) Object.Destroy(anim);
            foreach (var anim in model.GetComponentsInChildren<Animator>(true)) Object.Destroy(anim);

            foreach (var filter in model.GetComponentsInChildren<MeshFilter>(false))
            {
                string name = filter.transform.parent != null ? filter.transform.parent.name : filter.name;
                if (name.StartsWith("Ground"))
                {
                    // Бетонная площадка чуть выше земли, чтобы не мерцала.
                    filter.transform.position += Vector3.up * 0.03f;
                    continue;
                }
                // Навес и фонари не мешают проходу; плафоны — тоже.
                // Рамы ворот тоже: коллайдер-коробка закрыл бы проезд.
                if (name.StartsWith("Parking") || name.StartsWith("Gate") || filter.name.Contains("Light")) continue;

                var box = filter.gameObject.AddComponent<BoxCollider>(); // по габаритам меша
                var cover = filter.gameObject.AddComponent<CoverObject>();
                bool heavy = name.StartsWith("Military_Outpost") || name.StartsWith("Watchtower") || name.StartsWith("Transformer");
                cover.SetType(heavy ? CoverType.Heavy : CoverType.Light);
                covers.Add(cover);
            }
            return root;
        }

        static Transform Find(Transform root, string name)
        {
            foreach (var t in root.GetComponentsInChildren<Transform>(true))
                if (t.name == name) return t;
            return null;
        }

        static Bounds RendererBounds(Transform t)
        {
            var renderers = t.GetComponentsInChildren<Renderer>();
            Bounds b = renderers[0].bounds;
            foreach (var r in renderers) b.Encapsulate(r.bounds);
            return b;
        }
    }
}
