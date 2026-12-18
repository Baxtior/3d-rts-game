using System;
using System.Collections.Generic;
using LineOfFire.Combat;
using LineOfFire.Core;
using LineOfFire.Units;
using UnityEngine;
using UnityEngine.AI;

namespace LineOfFire.Fortifications
{
    /// <summary>Описание вида фортификации (пока один — окоп).</summary>
    public class FortificationDefinition
    {
        public string key;
        public string displayName;
        public int costSupply;
        /// <summary>Сколько секунд копает один инженер. Двое — вдвое быстрее.</summary>
        public float workSeconds;
        /// <summary>Длина (по локальной X), ширина (по Z).</summary>
        public Vector2 size;
    }

    public static class FortificationCatalog
    {
        public static FortificationDefinition Trench => new FortificationDefinition
        {
            key = "trench",
            displayName = "Окоп",
            costSupply = 30,
            workSeconds = 24f,
            size = new Vector2(8f, 1.6f)
        };

        public static FortificationDefinition Get(string key) => key == "trench" ? Trench : null;
    }

    /// <summary>
    /// Окоп: вырытая инженерами траншея на 5–6 бойцов. Пока роется — это только разметка.
    /// Готовый окоп — укрытие со всех сторон (CoverType.Trench): бойцы в нём защищены
    /// от огня и с фронта, и с фланга, и их труднее подавить. Обзор окоп не закрывает и проходу не мешает.
    /// </summary>
    public class Fortification : MonoBehaviour
    {
        static int nextId = 1;
        static readonly List<Fortification> all = new List<Fortification>();
        static readonly Dictionary<int, Fortification> byId = new Dictionary<int, Fortification>();

        public static IReadOnlyList<Fortification> All => all;
        public static bool TryGet(int id, out Fortification f) => byId.TryGetValue(id, out f);

        /// <summary>Появилась новая фортификация (для сетевой игры).</summary>
        public static event Action<Fortification> Created;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetStatics()
        {
            nextId = 1;
            all.Clear();
            byId.Clear();
            Created = null;
        }

        static readonly Color DirtColor = new Color(0.33f, 0.26f, 0.18f);
        static readonly Color ParapetColor = new Color(0.45f, 0.38f, 0.26f);

        public int Id { get; private set; }
        public int OwnerId { get; private set; }
        public FortificationDefinition Definition { get; private set; }
        public float Progress { get; private set; }
        public bool IsComplete => Progress >= 1f;
        public Vector3 Position => transform.position;

        readonly List<Renderer> renderers = new List<Renderer>();
        CoverObject cover;

        /// <summary>Заложить фортификацию. forcedId — для клиента сетевой игры (тот же Id, что у хоста).</summary>
        public static Fortification Create(FortificationDefinition def, int owner, Vector3 position, float yaw, int forcedId = 0)
        {
            var go = new GameObject($"{def.displayName}_{owner}");
            go.transform.SetPositionAndRotation(new Vector3(position.x, 0f, position.z), Quaternion.Euler(0f, yaw, 0f));
            var f = go.AddComponent<Fortification>();
            f.Setup(def, owner, forcedId);
            return f;
        }

        void Setup(FortificationDefinition def, int owner, int forcedId)
        {
            Definition = def;
            OwnerId = owner;
            Id = forcedId > 0 ? forcedId : nextId;
            nextId = Mathf.Max(nextId, Id + 1);
            all.Add(this);
            byId[Id] = this;

            // Низкий коллайдер по площади окопа: по нему считается укрытие.
            // Он ниже колена — обзор и стрельбу не закрывает, а навигация его не видит (сетка уже построена).
            var box = gameObject.AddComponent<BoxCollider>();
            box.size = new Vector3(def.size.x, 0.2f, def.size.y);
            box.center = new Vector3(0f, 0.1f, 0f);

            // Дно траншеи и бруствер (насыпь) по двум длинным сторонам.
            AddPart("Floor", new Vector3(def.size.x, 0.06f, def.size.y), new Vector3(0f, 0.03f, 0f), DirtColor);
            AddPart("ParapetFront", new Vector3(def.size.x + 0.6f, 0.45f, 0.6f), new Vector3(0f, 0.22f, def.size.y / 2f + 0.3f), ParapetColor);
            AddPart("ParapetBack", new Vector3(def.size.x + 0.6f, 0.3f, 0.5f), new Vector3(0f, 0.15f, -def.size.y / 2f - 0.25f), ParapetColor);
            ApplyVisual();

            Created?.Invoke(this);
        }

        void AddPart(string partName, Vector3 scale, Vector3 localPos, Color color)
        {
            GameObject p = GameObject.CreatePrimitive(PrimitiveType.Cube);
            p.name = partName;
            DestroyImmediate(p.GetComponent<Collider>());
            p.transform.SetParent(transform, false);
            p.transform.localPosition = localPos;
            p.transform.localScale = scale;
            p.GetComponent<Renderer>().sharedMaterial = Materials.Get(color);
            renderers.Add(p.GetComponent<Renderer>());
        }

        void OnDestroy()
        {
            all.Remove(this);
            if (byId.TryGetValue(Id, out var f) && f == this) byId.Remove(Id);
        }

        /// <summary>Инженер копает: seconds — сколько секунд работы он вложил.</summary>
        public void AddWork(float seconds)
        {
            if (IsComplete) return;
            SetProgress(Progress + seconds / Mathf.Max(1f, Definition.workSeconds));
        }

        /// <summary>Прогресс от хоста (клиент сетевой игры) или от работы инженеров.</summary>
        public void SetProgress(float value)
        {
            bool wasComplete = IsComplete;
            Progress = Mathf.Clamp01(value);
            ApplyVisual();
            if (!wasComplete && IsComplete) Complete();
        }

        void Complete()
        {
            cover = gameObject.AddComponent<CoverObject>();
            cover.SetType(CoverType.Trench);
            Physics.SyncTransforms();
            CoverPoints.AddTrench(cover, transform.position, transform.right, Definition.size.x);
        }

        /// <summary>Пока роется — бруствер растёт из земли.</summary>
        void ApplyVisual()
        {
            float k = Mathf.Lerp(0.15f, 1f, Progress);
            for (int i = 1; i < renderers.Count; i++)
            {
                Transform t = renderers[i].transform;
                Vector3 s = t.localScale;
                float full = i == 1 ? 0.45f : 0.3f;
                t.localScale = new Vector3(s.x, full * k, s.z);
                t.localPosition = new Vector3(t.localPosition.x, full * k / 2f, t.localPosition.z);
            }
        }

        /// <summary>
        /// Можно ли рыть здесь: место ровное и проходимое, нет построек, стен, домов и других окопов.
        /// Солдаты не мешают. Та же проверка выполняется в CommandBus (в том числе для приказов по сети).
        /// </summary>
        public static bool IsValid(FortificationDefinition def, Vector3 pos, float yawDegrees)
        {
            Quaternion rot = Quaternion.Euler(0f, yawDegrees, 0f);
            var half = new Vector3(def.size.x / 2f + 0.3f, 0.6f, def.size.y / 2f + 0.3f);
            Collider[] hits = Physics.OverlapBox(new Vector3(pos.x, 0.7f, pos.z), half, rot);
            foreach (Collider c in hits)
            {
                if (c.isTrigger) continue;
                Unit u = c.GetComponentInParent<Unit>();
                if (u != null)
                {
                    if (u.IsStructure) return false;
                    continue; // солдаты и машины не мешают
                }
                return false; // стена, дом, дерево, камень
            }
            // Окопы не накладываются друг на друга (их коллайдер ниже 0.2 м, его проверяем отдельно).
            foreach (Collider c in Physics.OverlapBox(new Vector3(pos.x, 0.1f, pos.z), new Vector3(half.x, 0.05f, half.z), rot))
                if (c.GetComponent<Fortification>() != null) return false;

            // Оба конца и центр — на проходимой земле.
            Vector3 axis = rot * Vector3.right * (def.size.x / 2f - 0.5f);
            return OnNavMesh(pos) && OnNavMesh(pos + axis) && OnNavMesh(pos - axis);
        }

        static bool OnNavMesh(Vector3 p) =>
            NavMesh.SamplePosition(p, out NavMeshHit hit, 0.8f, NavMesh.AllAreas) && Mathf.Abs(hit.position.y) < 0.6f;

        /// <summary>Ближайшая к точке позиция на оси окопа (куда идти копать).</summary>
        public Vector3 WorkPoint(Vector3 from)
        {
            Vector3 axis = transform.right;
            float half = Definition.size.x / 2f - 0.5f;
            float t = Mathf.Clamp(Vector3.Dot(from - transform.position, axis), -half, half);
            return transform.position + axis * t;
        }

        public void SetRenderVisible(bool visible)
        {
            foreach (Renderer r in renderers) r.enabled = visible;
        }
    }
}
