using LineOfFire.Core;
using UnityEngine;

namespace LineOfFire.Units
{
    /// <summary>
    /// Анимация модели боевой машины (танк T-80, БТР-80): башня поворачивается к цели, ствол
    /// поднимается на неё, при выстреле ствол откатывается, корпус вздрагивает, у дула вспышка;
    /// на ходу корпус приседает при разгоне и клюёт носом при торможении, колёса крутятся.
    /// Модель устроена так: корень → Hull → Turret → Gun → Muzzle; колёса — дети Hull.
    /// Только для вида: на симуляцию не влияет (стреляет и попадает UnitCombat).
    /// </summary>
    public class TankAnimator : MonoBehaviour
    {
        // Настройки по умолчанию — для танка; БТР задаёт свои через Configure.
        float TurretSpeed = 40f;      // град/с
        float GunSpeed = 12f;         // град/с
        float MinElevation = -5f, MaxElevation = 14f;
        float RecoilDistance = 0.55f; // м
        float RecoilReturn = 3f;      // 1/с
        float HullKick = 2.5f;        // град, вздрагивание корпуса от выстрела
        float FlashSize = 1f;

        Transform[] wheels;
        float wheelRadius = 0.5f;
        float wheelAngle;

        /// <summary>Сгоревший остов этой машины (по положению башни и ствола). null — остов танка.</summary>
        public System.Func<Quaternion, Quaternion, GameObject> WreckFactory;

        public void Configure(float turretSpeed, float gunSpeed, float minElevation, float maxElevation,
                              float recoilDistance, float hullKick, float flashSize)
        {
            TurretSpeed = turretSpeed;
            GunSpeed = gunSpeed;
            MinElevation = minElevation;
            MaxElevation = maxElevation;
            RecoilDistance = recoilDistance;
            RecoilReturn = recoilDistance < 0.2f ? 12f : 3f;
            HullKick = hullKick;
            FlashSize = flashSize;
        }

        /// <summary>Колёса крутятся вокруг своей оси X по пройденному пути.</summary>
        public void SetWheels(Transform[] wheelTransforms, float radius)
        {
            wheels = wheelTransforms;
            wheelRadius = Mathf.Max(0.1f, radius);
        }

        Transform hull, turret, gun, muzzle;
        Vector3 hullRestPos, gunRestPos;
        Unit unit;
        UnitCombat combat;

        float yaw, pitch;
        float recoil;
        float hullPitch, hullRoll;
        float speed, prevSpeed;
        Vector3 lastPosition;
        float flashUntil;
        float shakeSeed;
        GameObject flash;

        public Transform Muzzle => muzzle != null ? muzzle : (muzzle = transform.Find("Hull/Turret/Gun/Muzzle"));
        public Quaternion TurretLocalRotation => turret != null ? turret.localRotation : Quaternion.identity;
        public Quaternion GunLocalRotation => gun != null ? gun.localRotation : Quaternion.identity;

        void Start()
        {
            hull = transform.Find("Hull");
            turret = hull != null ? hull.Find("Turret") : null;
            gun = turret != null ? turret.Find("Gun") : null;
            muzzle = gun != null ? gun.Find("Muzzle") : null;
            if (hull != null) hullRestPos = hull.localPosition;
            if (gun != null) gunRestPos = gun.localPosition;

            unit = GetComponentInParent<Unit>();
            combat = unit != null ? unit.GetComponent<UnitCombat>() : null;
            lastPosition = transform.position;
            shakeSeed = (transform.position.x * 0.37f + transform.position.z * 0.11f) % 10f;
            UnitCombat.Fired += OnFired;
        }

        void OnDestroy()
        {
            UnitCombat.Fired -= OnFired;
            if (flash != null) Destroy(flash);
        }

        void OnFired(Unit shooter, Vector3 from, Vector3 to)
        {
            if (shooter != unit || unit == null) return;
            recoil = 1f;
            // Отдача: корпус откидывает назад от направления выстрела.
            Vector3 dir = transform.InverseTransformDirection((to - from).normalized);
            hullPitch -= HullKick * dir.z;
            hullRoll += HullKick * dir.x;
            // Если цель ещё не выбрана в аниматоре, сразу доворачиваем на точку выстрела.
            AimAt(to, 1000f);
            ShowFlash();
        }

        void LateUpdate()
        {
            if (hull == null) return;
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            // Скорость и ускорение вдоль корпуса по смещению — работает и на клиенте сетевой игры.
            Vector3 delta = transform.position - lastPosition;
            lastPosition = transform.position;
            float forwardSpeed = Vector3.Dot(delta / dt, transform.forward);
            speed = Mathf.Lerp(speed, forwardSpeed, 1f - Mathf.Exp(-6f * dt));
            float accel = (speed - prevSpeed) / dt;
            prevSpeed = speed;

            // Корпус: разгон — корма приседает (нос вверх), торможение — нос клюёт. Плюс мелкая дрожь на ходу.
            float targetPitch = Mathf.Clamp(-accel * 0.9f, -3f, 3f);
            hullPitch = Mathf.Lerp(hullPitch, targetPitch, 1f - Mathf.Exp(-4f * dt));
            hullRoll = Mathf.Lerp(hullRoll, 0f, 1f - Mathf.Exp(-4f * dt));
            float moving = Mathf.Clamp01(Mathf.Abs(speed) / 4f);
            float shake = Mathf.Sin(Time.time * 17f + shakeSeed) * 0.012f * moving;
            hull.localRotation = Quaternion.Euler(hullPitch, 0f, hullRoll);
            hull.localPosition = hullRestPos + Vector3.up * shake;

            if (wheels != null)
            {
                wheelAngle = (wheelAngle + speed * dt / wheelRadius * Mathf.Rad2Deg) % 360f;
                Quaternion spin = Quaternion.Euler(wheelAngle, 0f, 0f);
                foreach (var w in wheels) if (w != null) w.localRotation = spin;
            }

            // Башня и ствол: на текущую цель, без цели — вперёд по ходу.
            Unit target = combat != null ? combat.CurrentTarget : null;
            if (target != null && !target.IsDead) AimAt(target.EyePosition - Vector3.up * 0.6f, dt);
            else
            {
                yaw = Mathf.MoveTowardsAngle(yaw, 0f, TurretSpeed * 0.5f * dt);
                pitch = Mathf.MoveTowards(pitch, 0f, GunSpeed * dt);
            }
            turret.localRotation = Quaternion.Euler(0f, yaw, 0f);

            if (gun != null)
            {
                recoil = Mathf.MoveTowards(recoil, 0f, RecoilReturn * dt);
                // Откат резкий, накат плавный: форма кривой — квадрат остатка.
                float r = recoil * recoil;
                gun.localRotation = Quaternion.Euler(-pitch, 0f, 0f);
                gun.localPosition = gunRestPos - gun.localRotation * Vector3.forward * (RecoilDistance * r);
            }

            if (flash != null && Time.time > flashUntil) flash.SetActive(false);
        }

        void AimAt(Vector3 point, float dt)
        {
            if (turret == null) return;
            Vector3 local = hull.InverseTransformPoint(point) - turret.localPosition;
            float wantYaw = Mathf.Atan2(local.x, local.z) * Mathf.Rad2Deg;
            yaw = Mathf.MoveTowardsAngle(yaw, wantYaw, TurretSpeed * dt);

            if (gun == null) return;
            Vector3 fromGun = turret.InverseTransformPoint(point) - gun.localPosition;
            float flat = new Vector2(fromGun.x, fromGun.z).magnitude;
            float wantPitch = Mathf.Clamp(Mathf.Atan2(fromGun.y, Mathf.Max(flat, 0.1f)) * Mathf.Rad2Deg, MinElevation, MaxElevation);
            pitch = Mathf.MoveTowards(pitch, wantPitch, GunSpeed * dt);
        }

        void ShowFlash()
        {
            if (muzzle == null) return;
            // Не показываем вспышку танка, спрятанного туманом войны.
            var r = GetComponentInChildren<MeshRenderer>();
            if (r != null && !r.enabled) return;
            if (flash == null)
            {
                flash = GameObject.CreatePrimitive(PrimitiveType.Sphere);
                flash.name = "MuzzleFlash";
                Destroy(flash.GetComponent<Collider>());
                flash.GetComponent<Renderer>().sharedMaterial = Materials.GetTransparent(new Color(1f, 0.8f, 0.35f, 0.85f));
                flash.GetComponent<Renderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                flash.transform.SetParent(muzzle, false);
                flash.transform.localScale = new Vector3(0.9f, 0.9f, 1.6f) * FlashSize;
                flash.transform.localPosition = new Vector3(0f, 0f, 0.6f * FlashSize);
            }
            flash.SetActive(true);
            flashUntil = Time.time + 0.08f;
        }
    }
}
