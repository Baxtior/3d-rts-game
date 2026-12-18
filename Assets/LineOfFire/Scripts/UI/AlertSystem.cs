using System.Collections.Generic;
using LineOfFire.Abilities;
using LineOfFire.CameraControl;
using LineOfFire.Core;
using LineOfFire.Economy;
using LineOfFire.Units;
using LineOfFire.Visibility;
using UnityEngine;

namespace LineOfFire.UI
{
    public enum AlertType
    {
        UnitLost, BaseAttack, UnderAttack, PointLost, PointCaptured,
        EnemySpotted, EnemyBaseFound, UnitReady, BuildingDone, EnemyArtillery
    }

    /// <summary>
    /// Оповещения игрока — «пуш-уведомления в мозг». Следит за своими войсками, базой, точками
    /// и разведкой, проигрывает узнаваемый сигнал, пишет короткую строку слева и мигает точкой
    /// на мини-карте. Пробел переносит камеру к последнему событию, повторное нажатие — к предыдущему.
    /// Работает одинаково на хосте и на клиенте: смотрит только на то, что видно локальному игроку.
    /// </summary>
    public class AlertSystem : MonoBehaviour
    {
        public struct Alert
        {
            public AlertType type;
            public string text;
            public Vector3 position;
            public float time;
            public int count;
        }

        const float PollInterval = 0.25f;
        const float FeedSeconds = 6f;
        const float PingSeconds = 5f;
        const float StartGrace = 3f;

        static AlertSystem instance;
        public static IReadOnlyList<Alert> Recent => instance != null ? (IReadOnlyList<Alert>)instance.recent : System.Array.Empty<Alert>();

        int localPlayerId;
        RtsCameraController rig;
        AudioSource audioSource;
        float startTime, pollTimer;
        int jumpIndex;
        float lastJumpTime;

        readonly List<Alert> recent = new List<Alert>();
        readonly Dictionary<Unit, float> lastHealth = new Dictionary<Unit, float>();
        readonly HashSet<Unit> seenEnemies = new HashSet<Unit>();
        readonly HashSet<Unit> knownEnemyStructures = new HashSet<Unit>();
        readonly HashSet<Unit> constructed = new HashSet<Unit>();
        readonly List<(Vector3 pos, float time)> sightings = new List<(Vector3, float)>();
        readonly Dictionary<CapturePoint, int> pointOwners = new Dictionary<CapturePoint, int>();
        readonly Dictionary<AlertType, float> lastSound = new Dictionary<AlertType, float>();
        readonly Dictionary<Vector2Int, float> lastAttackCell = new Dictionary<Vector2Int, float>();
        readonly List<Unit> scratch = new List<Unit>();

        GUIStyle style;
        int styleVersion = -1;

        public void Init(int localPlayer, RtsCameraController rig)
        {
            instance = this;
            localPlayerId = localPlayer;
            this.rig = rig;
            audioSource = gameObject.AddComponent<AudioSource>();
            audioSource.spatialBlend = 0f;
            audioSource.playOnAwake = false;
            audioSource.volume = 0.8f;
            startTime = Time.time;
            Unit.Died += OnDied;
            Unit.Spawned += OnSpawned;
            ArtilleryStrike.Incoming += OnArtillery;
            foreach (CapturePoint p in CapturePoint.All) pointOwners[p] = p.OwnerId;
        }

        void OnDestroy()
        {
            Unit.Died -= OnDied;
            Unit.Spawned -= OnSpawned;
            ArtilleryStrike.Incoming -= OnArtillery;
            if (instance == this) instance = null;
        }

        // ---------- События ----------

        void OnDied(Unit u)
        {
            if (u == null || u.OwnerId != localPlayerId) return;
            lastHealth.Remove(u);
            if (u.IsStructure) Raise(AlertType.BaseAttack, $"Потеряна постройка: {u.DisplayName}", u.transform.position, 0f);
            else Raise(AlertType.UnitLost, "Юнит потерян", u.transform.position, 2.5f);
        }

        void OnSpawned(Unit u)
        {
            if (u == null || u.OwnerId != localPlayerId || Time.time - startTime < StartGrace) return;
            if (u.IsStructure) return; // о постройке скажем, когда её достроят
            Raise(AlertType.UnitReady, $"Готов: {u.DisplayName}", u.transform.position, 1.5f);
        }

        void OnArtillery(int owner, Vector3 center, float radius)
        {
            if (owner == localPlayerId) return;
            // Предупреждаем, только если под ударом есть свои.
            float r = radius + 10f;
            foreach (Unit u in Unit.All)
            {
                if (u.OwnerId != localPlayerId || u.IsDead) continue;
                Vector3 d = u.transform.position - center;
                if (d.x * d.x + d.z * d.z <= r * r)
                {
                    Raise(AlertType.EnemyArtillery, "Вражеская артиллерия! Уводи войска", center, 0f);
                    return;
                }
            }
        }

        // ---------- Наблюдение ----------

        void Update()
        {
            if (GameInput.JumpToAlertPressed) JumpToAlert();

            pollTimer -= Time.deltaTime;
            if (pollTimer > 0f) return;
            pollTimer = PollInterval;

            bool warm = Time.time - startTime >= StartGrace;
            scratch.Clear();
            scratch.AddRange(Unit.All);
            foreach (Unit u in scratch)
            {
                if (u == null || u.IsDead) continue;
                if (u.OwnerId == localPlayerId) WatchOwn(u, warm);
                else WatchEnemy(u, warm);
            }

            foreach (CapturePoint p in CapturePoint.All)
            {
                int was = pointOwners.TryGetValue(p, out int o) ? o : -1;
                if (p.OwnerId == was) continue;
                pointOwners[p] = p.OwnerId;
                if (p.OwnerId == localPlayerId) Raise(AlertType.PointCaptured, $"Точка «{p.DisplayName}» наша", p.transform.position, 0f);
                else if (was == localPlayerId) Raise(AlertType.PointLost, $"Точка «{p.DisplayName}» потеряна", p.transform.position, 0f);
            }

            sightings.RemoveAll(s => Time.time - s.time > 40f);
            recent.RemoveAll(a => Time.time - a.time > 60f);
        }

        void WatchOwn(Unit u, bool warm)
        {
            if (u.IsStructure && u.IsConstructed && constructed.Add(u) && warm)
                Raise(AlertType.BuildingDone, $"Построено: {u.DisplayName}", u.transform.position, 1f);

            float hp = u.Health;
            if (lastHealth.TryGetValue(u, out float was) && hp < was - 0.5f && warm)
            {
                Vector3 pos = u.transform.position;
                if (u.IsStructure)
                    Raise(AlertType.BaseAttack, "База атакована!", pos, 20f);
                else if (!IsOnScreen(pos))
                {
                    // Одна тревога на квадрат 60 м раз в 15 с, иначе бой превращается в шум.
                    var cell = new Vector2Int(Mathf.FloorToInt(pos.x / 60f), Mathf.FloorToInt(pos.z / 60f));
                    if (!lastAttackCell.TryGetValue(cell, out float t) || Time.time - t > 15f)
                    {
                        lastAttackCell[cell] = Time.time;
                        Raise(AlertType.UnderAttack, "Наши войска под огнём", pos, 4f);
                    }
                }
            }
            lastHealth[u] = hp;
        }

        void WatchEnemy(Unit u, bool warm)
        {
            if (!VisibilitySystem.IsVisibleTo(localPlayerId, u))
            {
                seenEnemies.Remove(u);
                return;
            }
            if (!seenEnemies.Add(u)) return;
            Vector3 pos = u.transform.position;

            if (u.IsStructure)
            {
                if (knownEnemyStructures.Add(u) && warm)
                    Raise(AlertType.EnemyBaseFound, $"Разведка: замечена постройка врага — {u.DisplayName}", pos, 3f);
                return;
            }
            // «Враг замечен» — только при новом контакте: рядом давно никого не видели.
            bool fresh = true;
            foreach (var s in sightings)
                if ((s.pos - pos).sqrMagnitude < 80f * 80f) { fresh = false; break; }
            sightings.Add((pos, Time.time));
            if (fresh && warm) Raise(AlertType.EnemySpotted, $"Враг замечен: {u.DisplayName}", pos, 3f);
        }

        bool IsOnScreen(Vector3 world)
        {
            Camera cam = rig != null ? rig.Camera : Camera.main;
            if (cam == null) return false;
            Vector3 v = cam.WorldToViewportPoint(world);
            return v.z > 0f && v.x > 0.05f && v.x < 0.95f && v.y > 0.05f && v.y < 0.95f;
        }

        // ---------- Оповещение ----------

        /// <summary>Поднять оповещение. soundCooldown — не чаще, чем раз в столько секунд на тип.</summary>
        public void Raise(AlertType type, string text, Vector3 position, float soundCooldown)
        {
            // Одинаковые события подряд склеиваем: «Юнит потерян ×3».
            for (int i = recent.Count - 1; i >= 0; i--)
            {
                Alert a = recent[i];
                if (a.type == type && a.text == text && Time.time - a.time < 4f)
                {
                    a.count++;
                    a.time = Time.time;
                    a.position = position;
                    recent[i] = a;
                    PlaySound(type, soundCooldown);
                    jumpIndex = 0;
                    return;
                }
            }
            recent.Add(new Alert { type = type, text = text, position = position, time = Time.time, count = 1 });
            jumpIndex = 0;
            PlaySound(type, soundCooldown);
        }

        void PlaySound(AlertType type, float cooldown)
        {
            if (audioSource == null) return;
            if (lastSound.TryGetValue(type, out float t) && Time.time - t < cooldown) return;
            lastSound[type] = Time.time;
            audioSource.PlayOneShot(AlertSounds.Get(type), Importance(type) >= 2 ? 1f : 0.7f);
        }

        static int Importance(AlertType type)
        {
            switch (type)
            {
                case AlertType.BaseAttack:
                case AlertType.EnemyArtillery:
                case AlertType.PointLost:
                    return 2;
                case AlertType.UnitLost:
                case AlertType.UnderAttack:
                case AlertType.EnemySpotted:
                case AlertType.EnemyBaseFound:
                    return 1;
                default:
                    return 0;
            }
        }

        public static Color ColorOf(AlertType type)
        {
            switch (type)
            {
                case AlertType.BaseAttack:
                case AlertType.EnemyArtillery: return new Color(1f, 0.25f, 0.2f);
                case AlertType.UnitLost:
                case AlertType.UnderAttack:
                case AlertType.PointLost: return new Color(1f, 0.6f, 0.2f);
                case AlertType.EnemySpotted:
                case AlertType.EnemyBaseFound: return new Color(1f, 0.9f, 0.3f);
                default: return new Color(0.5f, 1f, 0.55f);
            }
        }

        void JumpToAlert()
        {
            if (recent.Count == 0 || rig == null) return;
            // Сначала к самому свежему важному событию, дальше — назад по списку.
            if (Time.time - lastJumpTime > 4f) jumpIndex = 0;
            lastJumpTime = Time.time;
            var order = new List<Alert>(recent);
            order.Sort((a, b) => b.time.CompareTo(a.time));
            Alert target = order[jumpIndex % order.Count];
            jumpIndex++;
            rig.JumpTo(target.position);
        }

        // ---------- Мини-карта ----------

        /// <summary>Мигающие точки событий для мини-карты.</summary>
        public static IEnumerable<(Vector3 pos, Color color, float age)> Pings()
        {
            if (instance == null) yield break;
            foreach (Alert a in instance.recent)
            {
                float age = Time.time - a.time;
                if (age > PingSeconds || Importance(a.type) == 0) continue;
                yield return (a.position, ColorOf(a.type), age);
            }
        }

        // ---------- Лента слева ----------

        void OnGUI()
        {
            if (Event.current.type != EventType.Repaint || recent.Count == 0) return;
            if (style == null || styleVersion != UIScale.Version)
            {
                style = new GUIStyle(GUI.skin.label) { fontSize = UIScale.Font(15), fontStyle = FontStyle.Bold, wordWrap = false };
                styleVersion = UIScale.Version;
            }
            float y = UIScale.Height * 0.3f;
            int shown = 0;
            Color old = GUI.color;
            for (int i = recent.Count - 1; i >= 0 && shown < 5; i--)
            {
                Alert a = recent[i];
                float age = Time.time - a.time;
                if (age > FeedSeconds) continue;
                float alpha = Mathf.Clamp01((FeedSeconds - age) / 1.5f);
                Color c = ColorOf(a.type);
                GUI.color = new Color(0f, 0f, 0f, 0.55f * alpha);
                GUI.DrawTexture(UIScale.R(10f, y, 360f, 26f), Texture2D.whiteTexture);
                GUI.color = new Color(c.r, c.g, c.b, alpha);
                GUI.DrawTexture(UIScale.R(10f, y, 5f, 26f), Texture2D.whiteTexture);
                GUI.color = Color.white;
                style.normal.textColor = new Color(c.r, c.g, c.b, alpha);
                string line = a.count > 1 ? $"{a.text} ×{a.count}" : a.text;
                UIScale.Label(UIScale.R(22f, y + 2f, 350f, 24f), line, style);
                y += 30f;
                shown++;
            }
            if (shown > 0)
            {
                style.normal.textColor = new Color(1f, 1f, 1f, 0.6f);
                UIScale.Label(UIScale.R(14f, y, 350f, 22f), "Пробел — к месту события", style);
            }
            GUI.color = old;
        }
    }
}
