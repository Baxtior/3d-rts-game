using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Animations;
using UnityEngine.Playables;

namespace LineOfFire.Units
{
    /// <summary>
    /// Анимация бойца клипами Mixamo (Resources/Animations/Soldier) через Humanoid-ретаргет.
    /// Состояния: стоит, идёт, бежит, пригнулся (прижат огнём или в укрытии), ползёт (подавлен),
    /// ранен (лежит), погиб (падает, тело остаётся на поле ненадолго). Поверх ног — стрельба
    /// руками, пока у бойца есть цель. Скорость берётся из смещения юнита, поэтому работает и
    /// на клиенте сетевой игры. Только для вида: на симуляцию не влияет.
    /// </summary>
    [RequireComponent(typeof(Animator))]
    public class SoldierAnimator : MonoBehaviour
    {
        const string ClipFolder = "Animations/Soldier";
        const float WalkClipSpeed = 1.08f;  // м/с, с которой шагает клип ходьбы
        const float RunClipSpeed = 3.0f;    // м/с у клипа бега
        const float CrawlClipSpeed = 0.55f; // м/с у клипа ползания
        const float MovingThreshold = 0.25f;
        const float BlendTime = 0.2f;       // с, переход между состояниями
        const float FireHold = 0.6f;        // с, сколько руки «стреляют» после выстрела
        const float CorpseLifetime = 20f;

        enum State { Idle, Walk, Run, Crouch, Crawl, Death, Count }
        static readonly string[] ClipNames = { "Idle", "Walk", "Run", "Crouch", "Crawl", "Death" };

        static Dictionary<string, AnimationClip> clips;
        static AvatarMask upperBodyMask;

        Animator animator;
        PlayableGraph graph;
        AnimationMixerPlayable mixer;
        AnimationLayerMixerPlayable layers;
        readonly AnimationClipPlayable[] states = new AnimationClipPlayable[(int)State.Count];
        readonly float[] weights = new float[(int)State.Count];
        AnimationClipPlayable fire;
        float fireWeight;
        bool ready;

        Unit unit;
        UnitBrain brain;
        UnitCombat combat;
        Transform unitRoot;
        Vector3 lastPosition;
        float speed;
        float lastFireTime = -100f;
        bool lyingDown; // ранен или погиб: клип падения уже запущен
        bool dead;

        /// <summary>Есть ли у бойца анимации (иначе Unit сам наклоняет и сжимает модель).</summary>
        public bool IsAnimated => ready;

        void Awake()
        {
            animator = GetComponent<Animator>();
            if (!LoadClips() || animator.avatar == null || !animator.avatar.isHuman) return;

            graph = PlayableGraph.Create("Soldier");
            graph.SetTimeUpdateMode(DirectorUpdateMode.GameTime);
            mixer = AnimationMixerPlayable.Create(graph, (int)State.Count);
            for (int i = 0; i < (int)State.Count; i++)
            {
                states[i] = AnimationClipPlayable.Create(graph, clips[ClipNames[i]]);
                // Ноги на земле в клипах ходьбы и бега: Humanoid сам поправит их по IK стоп.
                states[i].SetApplyFootIK(i != (int)State.Death && i != (int)State.Crawl);
                graph.Connect(states[i], 0, mixer, i);
            }
            states[(int)State.Death].Pause();

            fire = AnimationClipPlayable.Create(graph, clips["Fire"]);
            layers = AnimationLayerMixerPlayable.Create(graph, 2);
            graph.Connect(mixer, 0, layers, 0);
            graph.Connect(fire, 0, layers, 1);
            layers.SetInputWeight(0, 1f);
            layers.SetLayerMaskFromAvatarMask(1, UpperBodyMask());

            var output = AnimationPlayableOutput.Create(graph, "Animation", animator);
            output.SetSourcePlayable(layers);

            // У каждого бойца свой сдвиг по времени, чтобы взвод не шагал в ногу.
            float offset = Random.value * 10f;
            foreach (var s in states) s.SetTime(offset);
            weights[(int)State.Idle] = 1f;
            ApplyWeights();
            graph.Play();
            ready = true;
        }

        void Start()
        {
            unit = GetComponentInParent<Unit>();
            if (unit != null)
            {
                unitRoot = unit.transform;
                brain = unit.GetComponent<UnitBrain>();
                combat = unit.GetComponent<UnitCombat>();
            }
            else unitRoot = transform;
            lastPosition = unitRoot.position;
            UnitCombat.Fired += OnFired;
            Unit.Died += OnUnitDied;
        }

        void OnDestroy()
        {
            UnitCombat.Fired -= OnFired;
            Unit.Died -= OnUnitDied;
            if (graph.IsValid()) graph.Destroy();
        }

        void OnFired(Unit shooter, Vector3 from, Vector3 to)
        {
            if (shooter == unit) lastFireTime = Time.time;
        }

        /// <summary>Боец погиб: модель остаётся на месте, падает и через какое-то время исчезает.</summary>
        void OnUnitDied(Unit who)
        {
            if (who != unit || dead || !ready) return;
            dead = true;
            bool visible = false;
            foreach (var r in GetComponentsInChildren<Renderer>())
                if (r.enabled) { visible = true; break; }
            if (!visible) return; // в тумане войны тело не видно: просто исчезнет вместе с юнитом

            transform.SetParent(null, true);
            name = "SoldierCorpse";
            StartLyingDown();
            Destroy(gameObject, CorpseLifetime);
            unit = null;
        }

        void StartLyingDown()
        {
            if (lyingDown) return;
            lyingDown = true;
            var death = states[(int)State.Death];
            death.SetTime(0);
            death.SetDone(false);
            death.Play();
        }

        void LateUpdate()
        {
            if (!ready) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            // Скорость по смещению (на клиенте юнит двигает не агент, а сеть).
            if (!dead)
            {
                Vector3 delta = unitRoot.position - lastPosition;
                delta.y = 0f;
                lastPosition = unitRoot.position;
                float instant = delta.magnitude / dt;
                speed = Mathf.Lerp(speed, Mathf.Min(instant, 12f), 1f - Mathf.Exp(-8f * dt));
            }
            else speed = 0f;

            State state = ChooseState();
            if (state == State.Death) StartLyingDown();
            else if (lyingDown && !dead)
            {
                // Медик поднял раненого.
                lyingDown = false;
                states[(int)State.Death].Pause();
            }

            // Скорость клипов под скорость шага, чтобы ноги не скользили.
            bool moving = speed > MovingThreshold;
            states[(int)State.Walk].SetSpeed(Mathf.Clamp(speed / WalkClipSpeed, 0.6f, 2f));
            states[(int)State.Run].SetSpeed(Mathf.Clamp(speed / RunClipSpeed, 0.7f, 1.8f));
            states[(int)State.Crawl].SetSpeed(moving ? Mathf.Clamp(speed / CrawlClipSpeed, 0.6f, 2.5f) : 0f);

            float step = dt / BlendTime;
            for (int i = 0; i < weights.Length; i++)
                weights[i] = Mathf.MoveTowards(weights[i], i == (int)state ? 1f : 0f, step);
            ApplyWeights();

            // Руки стреляют: недавний выстрел или цель есть и боец стоит, сидит или идёт.
            bool canAim = state == State.Idle || state == State.Walk || state == State.Crouch;
            bool aiming = canAim && (Time.time - lastFireTime < FireHold ||
                                     (combat != null && combat.CurrentTarget != null));
            fireWeight = Mathf.MoveTowards(fireWeight, aiming ? 1f : 0f, step);
            layers.SetInputWeight(1, fireWeight);
            // Отдача только во время стрельбы, иначе руки держат винтовку в первом кадре клипа.
            bool shooting = Time.time - lastFireTime < FireHold;
            fire.SetSpeed(shooting ? 1f : 0f);
        }

        State ChooseState()
        {
            if (dead || (unit != null && (unit.IsWounded || unit.IsDead))) return State.Death;
            bool moving = speed > MovingThreshold;
            if (unit != null)
            {
                switch (unit.SuppressionState)
                {
                    case SuppressionState.Suppressed:
                        return State.Crawl;
                    case SuppressionState.Pinned:
                        if (!moving) return State.Crouch;
                        break;
                }
                if (!moving && brain != null && brain.InCover) return State.Crouch;
            }
            if (!moving) return State.Idle;
            return speed < (WalkClipSpeed + RunClipSpeed) * 0.5f + 0.4f ? State.Walk : State.Run;
        }

        void ApplyWeights()
        {
            float sum = 0f;
            foreach (float w in weights) sum += w;
            if (sum <= 0f) sum = 1f;
            for (int i = 0; i < weights.Length; i++) mixer.SetInputWeight(i, weights[i] / sum);
        }

        static bool LoadClips()
        {
            if (clips != null) return clips.Count > 0;
            clips = new Dictionary<string, AnimationClip>();
            foreach (var clip in Resources.LoadAll<AnimationClip>(ClipFolder))
                if (!clip.name.StartsWith("__preview")) clips[clip.name] = clip;
            foreach (string n in ClipNames)
                if (!clips.ContainsKey(n)) { Fail(n); return false; }
            if (!clips.ContainsKey("Fire")) { Fail("Fire"); return false; }
            return true;
        }

        static void Fail(string name)
        {
            Debug.LogWarning($"[Line of Fire] Нет анимации бойца «{name}» в Resources/{ClipFolder}. Бойцы будут без анимации.");
            clips.Clear();
        }

        /// <summary>Руки и голова: стрельба поверх ходьбы, ноги и корпус остаются от основного клипа.</summary>
        static AvatarMask UpperBodyMask()
        {
            if (upperBodyMask != null) return upperBodyMask;
            upperBodyMask = new AvatarMask();
            for (int i = 0; i < (int)AvatarMaskBodyPart.LastBodyPart; i++)
                upperBodyMask.SetHumanoidBodyPartActive((AvatarMaskBodyPart)i, false);
            upperBodyMask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.Head, true);
            upperBodyMask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftArm, true);
            upperBodyMask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightArm, true);
            upperBodyMask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.LeftFingers, true);
            upperBodyMask.SetHumanoidBodyPartActive(AvatarMaskBodyPart.RightFingers, true);
            return upperBodyMask;
        }
    }
}
