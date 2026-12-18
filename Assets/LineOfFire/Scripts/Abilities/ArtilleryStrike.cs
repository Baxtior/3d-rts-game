using System.Collections.Generic;
using LineOfFire.Combat;
using LineOfFire.Core;
using LineOfFire.Units;
using UnityEngine;

namespace LineOfFire.Abilities
{
    /// <summary>
    /// Артудар: после задержки по кругу падают снаряды. Место удара видно обеим сторонам
    /// красным кругом — у противника есть пара секунд, чтобы увести бойцов.
    /// Урон считает только хост (simulate), клиент рисует взрывы сам.
    /// </summary>
    public class ArtilleryStrike : MonoBehaviour
    {
        /// <summary>Вид удара: обычный артудар, высокоточный («Эгида»), огневой вал («Монолит»).</summary>
        public enum Profile { Standard, Precision, Barrage }

        struct Settings
        {
            public int shells;
            public float interval, damage, blast, suppressionRadius, armorFactor, scatter;
        }

        static Settings For(Profile p)
        {
            switch (p)
            {
                case Profile.Precision:
                    // Управляемые ракеты: почти без разброса, бьют сверху в крышу — броня не спасает.
                    return new Settings { shells = 2, interval = 0.6f, damage = 420f, blast = 3.5f, suppressionRadius = 7f, armorFactor = 1f, scatter = 0.3f };
                case Profile.Barrage:
                    return new Settings { shells = 22, interval = 0.25f, damage = 110f, blast = 5f, suppressionRadius = 10f, armorFactor = 0.5f, scatter = 1f };
                default:
                    return new Settings { shells = 8, interval = 0.45f, damage = 120f, blast = 5f, suppressionRadius = 9f, armorFactor = 0.5f, scatter = 1f };
            }
        }

        Settings settings;
        int owner;
        float radius;
        bool simulate;
        int shellsLeft;
        float timer;
        GameObject marker;

        /// <summary>Объявлен артудар: владелец, центр, радиус (для оповещений).</summary>
        public static event System.Action<int, Vector3, float> Incoming;

        public static void Spawn(int owner, Vector3 center, float radius, float delay, bool simulate,
                                 Profile profile = Profile.Standard)
        {
            Incoming?.Invoke(owner, center, radius);
            var go = new GameObject("ArtilleryStrike");
            go.transform.position = center;
            var a = go.AddComponent<ArtilleryStrike>();
            a.owner = owner;
            a.radius = radius;
            a.simulate = simulate;
            a.timer = delay;
            a.settings = For(profile);
            a.shellsLeft = a.settings.shells;
            a.BuildMarker();
        }

        void BuildMarker()
        {
            marker = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            marker.name = "StrikeMarker";
            Destroy(marker.GetComponent<Collider>());
            marker.transform.SetParent(transform, false);
            marker.transform.localScale = new Vector3(radius * 2f, 0.01f, radius * 2f);
            marker.transform.localPosition = new Vector3(0f, 0.1f, 0f);
            var r = marker.GetComponent<Renderer>();
            r.sharedMaterial = Materials.GetTransparent(new Color(1f, 0.15f, 0.1f, 0.22f));
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        void Update()
        {
            timer -= Time.deltaTime;
            if (timer > 0f) return;
            if (shellsLeft <= 0)
            {
                Destroy(gameObject);
                return;
            }
            shellsLeft--;
            timer = settings.interval;
            FireShell();
            if (shellsLeft == 0) timer = 1f; // маркер чуть задерживается после последнего снаряда
        }

        void FireShell()
        {
            Vector2 offset;
            if (simulate)
            {
                // Случайность симуляции — из SimRandom, как вся стрельба.
                float angle = SimRandom.Value() * Mathf.PI * 2f;
                float dist = Mathf.Sqrt(SimRandom.Value()) * radius * settings.scatter;
                offset = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * dist;
            }
            else
            {
                offset = Random.insideUnitCircle * radius * settings.scatter;
            }
            Vector3 point = transform.position + new Vector3(offset.x, 0f, offset.y);
            Explosion.Spawn(point + Vector3.up, 7f);
            if (simulate) ApplyDamage(point, settings);
        }

        static readonly List<Unit> victims = new List<Unit>();

        static void ApplyDamage(Vector3 point, Settings st)
        {
            victims.Clear();
            foreach (Unit u in Unit.All)
            {
                if (!u.IsTargetable || u.IsDrone) continue;
                Vector3 d = u.transform.position - point;
                d.y = 0f;
                if (d.sqrMagnitude <= st.suppressionRadius * st.suppressionRadius) victims.Add(u);
            }

            foreach (Unit u in victims)
            {
                if (u == null || u.IsDead) continue;
                Vector3 d = u.transform.position - point;
                d.y = 0f;
                float dist = d.magnitude;
                u.AddSuppression(50f * (1f - dist / st.suppressionRadius), null);
                if (dist > st.blast) continue;

                float damage = st.damage * (1f - dist / st.blast * 0.6f);
                if (u.IsArmored) damage *= st.armorFactor;
                // Снаряд падает сверху: окоп спасает лучше, чем стенка или мешки.
                float cover = CoverObject.GetProtection(u, point + Vector3.up * 30f);
                damage *= 1f - cover * 0.6f;
                u.TakeDamage(damage, null);
                if (u.Modules != null && !u.IsDead) u.Modules.OnHit(damage);
            }
        }
    }
}
