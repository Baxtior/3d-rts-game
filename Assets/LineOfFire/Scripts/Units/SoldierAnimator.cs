using UnityEngine;

namespace LineOfFire.Units
{
    /// <summary>
    /// Простая процедурная анимация бойца на скелете модели (готовых анимаций у модели нет):
    /// руки держат оружие перед собой, при движении ноги шагают, корпус чуть покачивается.
    /// Скорость берётся из смещения юнита, поэтому работает и на клиенте сетевой игры.
    /// Только для вида: на симуляцию не влияет.
    /// </summary>
    public class SoldierAnimator : MonoBehaviour
    {
        const float StrideLength = 1.5f;   // м за полный цикл шага (два шага)
        const float ThighSwing = 30f;      // градусы
        const float KneeBend = 50f;
        const float FullSpeed = 3.5f;      // м/с, при которой шаг полный

        struct Bone
        {
            public Transform t;
            public Quaternion rest;
        }

        // Названия костей в модели "3 soldier low poly": Bone.NNN_<имя бойца>.
        Bone hips, spine;
        Bone thighL, shinL, thighR, shinR;
        Bone upperArmL, foreArmL, upperArmR, foreArmR;
        Bone[] all;
        bool ready;

        Transform unitRoot;
        Vector3 lastPosition;
        float speed;
        float phase;
        SkinnedMeshRenderer[] skins;

        void Start()
        {
            unitRoot = transform.parent != null && transform.parent.parent != null ? transform.parent.parent : transform;
            lastPosition = unitRoot.position;
            skins = GetComponentsInChildren<SkinnedMeshRenderer>(true);

            hips = Find("Bone_");
            spine = Find("Bone.003_");
            // Какая нога и рука левая, решаем по положению относительно модели, а не по названию.
            Bone legA = Find("Bone.007_"), legB = Find("Bone.010_");
            Bone armA = Find("Bone.013_"), armB = Find("Bone.036_");
            Bone shinA = Find("Bone.008_"), shinB = Find("Bone.011_");
            Bone foreA = Find("Bone.014_"), foreB = Find("Bone.037_");
            if (legA.t == null || legB.t == null || armA.t == null || armB.t == null) return;

            bool aIsRightLeg = Side(legA.t) > 0f;
            thighR = aIsRightLeg ? legA : legB; shinR = aIsRightLeg ? shinA : shinB;
            thighL = aIsRightLeg ? legB : legA; shinL = aIsRightLeg ? shinB : shinA;
            bool aIsRightArm = Side(armA.t) > 0f;
            upperArmR = aIsRightArm ? armA : armB; foreArmR = aIsRightArm ? foreA : foreB;
            upperArmL = aIsRightArm ? armB : armA; foreArmL = aIsRightArm ? foreB : foreA;

            all = new[] { hips, spine, thighL, shinL, thighR, shinR, upperArmL, foreArmL, upperArmR, foreArmR };
            ready = true;
        }

        Bone Find(string prefix)
        {
            Transform t = FindPrefix(transform, prefix);
            return new Bone { t = t, rest = t != null ? t.localRotation : Quaternion.identity };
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

        float Side(Transform t) => Vector3.Dot(t.position - transform.position, transform.right);

        void LateUpdate()
        {
            if (!ready) return;

            float dt = Time.deltaTime;
            if (dt > 0f)
            {
                Vector3 delta = unitRoot.position - lastPosition;
                delta.y = 0f;
                float instant = delta.magnitude / dt;
                speed = Mathf.Lerp(speed, Mathf.Min(instant, 10f), 1f - Mathf.Exp(-10f * dt));
            }
            lastPosition = unitRoot.position;

            // Невидимых (туман войны) не анимируем.
            bool visible = false;
            foreach (var s in skins) if (s != null && s.enabled) { visible = true; break; }
            if (!visible) return;

            float move = Mathf.Clamp01(speed / FullSpeed);
            if (move < 0.05f) move = 0f;
            phase = Mathf.Repeat(phase + speed * dt / StrideLength * Mathf.PI * 2f, Mathf.PI * 2f);

            foreach (var b in all) if (b.t != null) b.t.localRotation = b.rest;

            Vector3 up = transform.up, fwd = transform.forward, right = transform.right;

            // Корпус: лёгкий наклон вперёд на ходу и покачивание.
            if (spine.t != null)
                spine.t.rotation = Quaternion.AngleAxis(6f * move, right)
                                 * Quaternion.AngleAxis(Mathf.Sin(phase) * 4f * move, up) * spine.t.rotation;

            // Ноги. Положительный угол вокруг "вправо" уводит ногу назад.
            Leg(thighR, shinR, phase, move, right);
            Leg(thighL, shinL, phase + Mathf.PI, move, right);

            // Руки держат оружие перед грудью: плечо вниз и чуть вперёд, предплечье вперёд и к центру.
            Arm(upperArmR, foreArmR, +1f, up, fwd, right);
            Arm(upperArmL, foreArmL, -1f, up, fwd, right);
        }

        static void Leg(Bone thigh, Bone shin, float p, float move, Vector3 right)
        {
            if (thigh.t == null || move <= 0f) return;
            float swing = -Mathf.Sin(p) * ThighSwing * move;           // вперёд — отрицательный угол
            thigh.t.rotation = Quaternion.AngleAxis(swing, right) * thigh.t.rotation;
            if (shin.t == null) return;
            // Колено сгибается, пока нога идёт вперёд по воздуху.
            float bend = Mathf.Max(0f, Mathf.Cos(p)) * KneeBend * move;
            shin.t.rotation = Quaternion.AngleAxis(bend, right) * shin.t.rotation;
        }

        static void Arm(Bone upper, Bone fore, float side, Vector3 up, Vector3 fwd, Vector3 right)
        {
            if (upper.t != null)
            {
                Vector3 target = (-up * 0.85f + fwd * 0.3f + right * side * 0.12f).normalized;
                upper.t.rotation = Quaternion.FromToRotation(upper.t.up, target) * upper.t.rotation;
            }
            if (fore.t != null)
            {
                // Правая (спусковой крючок) ближе к телу, левая (цевьё) дальше вперёд.
                Vector3 target = side > 0f
                    ? (fwd * 0.85f + up * 0.2f - right * 0.45f).normalized
                    : (fwd * 0.9f + up * 0.3f + right * 0.5f).normalized;
                fore.t.rotation = Quaternion.FromToRotation(fore.t.up, target) * fore.t.rotation;
            }
        }
    }
}
