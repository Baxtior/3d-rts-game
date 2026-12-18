using LineOfFire.Core;
using UnityEngine;

namespace LineOfFire.Units
{
    /// <summary>
    /// Анимация модели танка: башня поворачивается к цели, ствол поднимается на неё,
    /// при выстреле ствол откатывается, корпус вздрагивает, у дула вспышка;
    /// на ходу корпус приседает при разгоне и клюёт носом при торможении.
    /// Только для вида: на симуляцию не влияет (стреляет и попадает UnitCombat).
    /// </summary>
    public class TankAnimator : MonoBehaviour
    {
        const float TurretSpeed = 40f;      // град/с
        const float GunSpeed = 12f;         // град/с
        const float MinElevation = -5f, MaxElevation = 14f;
        const float RecoilDistance = 0.55f; // м
        const float RecoilReturn = 3f;      // 1/с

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
            hullPitch -= 2.5f * dir.z;
            hullRoll += 2.5f * dir.x;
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
                flash.transform.localScale = new Vector3(0.9f, 0.9f, 1.6f);
                flash.transform.localPosition = new Vector3(0f, 0f, 0.6f);
            }
            flash.SetActive(true);
            flashUntil = Time.time + 0.08f;
        }
    }
}
