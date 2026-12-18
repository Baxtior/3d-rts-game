using UnityEngine;
using UnityEngine.AI;

namespace LineOfFire.Units
{
    /// <summary>
    /// Вождение техники с массой. Путь по-прежнему ищет NavMeshAgent, а скорость и поворот
    /// считает этот компонент: машина едет только туда, куда смотрит корпус (без скольжения боком),
    /// разгоняется по удельной мощности, тормозит с учётом инерции, сбрасывает ход в поворотах
    /// и в гору. Гусеничная разворачивается на месте, колёсной для поворота нужен ход.
    /// Близкую точку позади машина берёт задним ходом.
    /// </summary>
    [RequireComponent(typeof(NavMeshAgent))]
    public class VehicleDrive : MonoBehaviour
    {
        const float PivotAngle = 50f;        // гусеничная: больше этого угла — сначала разворот на месте
        const float ReverseAngle = 130f;     // точка почти позади…
        const float ReverseMaxDistance = 25f; // …и близко — едем задом
        const float ReverseSpeedFactor = 0.4f;

        Unit unit;
        NavMeshAgent agent;
        UnitDefinition def;
        float speed;          // текущая скорость вдоль корпуса, м/с (минус — задний ход)
        bool pivoting;
        bool reversing;
        float accel, brake;

        /// <summary>Машина сейчас сама рулит к цели (стрельба не должна крутить корпус).</summary>
        public bool Steering { get; private set; }

        /// <summary>Скорость вдоль корпуса, м/с.</summary>
        public float Speed => speed;

        public void Setup(Unit owner, NavMeshAgent navAgent, UnitDefinition definition)
        {
            unit = owner;
            agent = navAgent;
            def = definition;
            accel = UnitPhysics.VehicleAcceleration(def);
            brake = UnitPhysics.VehicleBraking(def);
            agent.updateRotation = false;
            agent.autoBraking = false;
            // Своё ускорение агента почти выключено: скорость задаём сами каждый кадр.
            agent.acceleration = 0.5f;
            agent.angularSpeed = 0f;
            speed = 0f;
        }

        void Update()
        {
            if (unit == null || agent == null || !agent.enabled || !agent.isOnNavMesh || unit.IsDead) { speed = 0f; Steering = false; return; }
            float dt = Time.deltaTime;
            if (dt <= 0f) return;

            if (agent.isStopped) { speed = 0f; Steering = false; return; }

            float maxSpeed = def.speed * unit.SpeedFactor * UnitPhysics.VehicleSlopeFactor(def, unit.Grade);
            float target = 0f;
            Vector3 fwd = transform.forward; fwd.y = 0f; fwd.Normalize();

            bool hasGoal = agent.hasPath && !agent.pathPending;
            float remaining = hasGoal ? agent.remainingDistance : 0f;
            if (agent.pathPending) { target = speed; Steering = true; }
            else if (hasGoal && remaining > agent.stoppingDistance + 0.05f)
            {
                Steering = true;
                Vector3 desired = agent.desiredVelocity; desired.y = 0f;
                if (desired.sqrMagnitude < 0.0001f)
                {
                    desired = agent.steeringTarget - transform.position; desired.y = 0f;
                }
                float angle = desired.sqrMagnitude > 0.0001f ? Vector3.Angle(fwd, desired) : 0f;

                // Задний ход: цель позади и рядом. Решаем один раз в начале манёвра, чтобы не дёргаться.
                if (Mathf.Abs(speed) < 0.3f)
                    reversing = angle > ReverseAngle && remaining < ReverseMaxDistance && IsLastLeg();
                else if (reversing && angle < 90f) reversing = false;

                Vector3 face = reversing ? -desired : desired;
                float faceAngle = reversing ? 180f - angle : angle;

                // Поворот корпуса.
                float yawRate = def.tracked
                    ? UnitPhysics.PivotRate(def) * (pivoting ? 1f : 1.25f)
                    : UnitPhysics.WheeledYawRate(def, Mathf.Max(Mathf.Abs(speed), 0.6f));
                if (face.sqrMagnitude > 0.0001f)
                {
                    Quaternion look = Quaternion.LookRotation(face.normalized);
                    transform.rotation = Quaternion.RotateTowards(transform.rotation, look, yawRate * dt);
                }

                // Сколько хода можно держать при таком угле.
                float turnFactor;
                if (def.tracked)
                {
                    // Гусеницы: на крутом угле — стоп и разворот на месте (с гистерезисом).
                    if (faceAngle > PivotAngle) pivoting = true;
                    else if (faceAngle < PivotAngle * 0.4f) pivoting = false;
                    turnFactor = pivoting ? 0f : Mathf.Lerp(1f, 0.45f, faceAngle / PivotAngle);
                }
                else
                {
                    // Колёса: сбрасываем ход перед крутым поворотом, но не до нуля — без хода не повернуть.
                    turnFactor = Mathf.Lerp(1f, 0.3f, Mathf.Clamp01(faceAngle / 90f));
                }

                target = maxSpeed * turnFactor * (reversing ? ReverseSpeedFactor : 1f);
                // Тормозим заранее: v² = 2·a·s — тяжёлая машина начинает сбрасывать ход раньше.
                float brakeCap = Mathf.Sqrt(2f * brake * Mathf.Max(0f, remaining - agent.stoppingDistance));
                target = Mathf.Min(target, Mathf.Max(brakeCap, 0.4f)); // последние сантиметры — накатом
                if (reversing) target = -target;
            }
            else
            {
                Steering = false;
                pivoting = false;
                reversing = false;
                if (hasGoal && remaining <= agent.stoppingDistance + 0.05f && Mathf.Abs(speed) < 0.2f) agent.ResetPath();
            }

            // Разгон по мощности, торможение по инерции.
            bool slowingDown = Mathf.Abs(target) < Mathf.Abs(speed) || Mathf.Sign(target) != Mathf.Sign(speed) && Mathf.Abs(speed) > 0.01f;
            float rate = slowingDown ? brake : accel;
            speed = Mathf.MoveTowards(speed, target, rate * dt);

            agent.velocity = fwd * speed;
        }

        bool IsLastLeg()
        {
            var corners = agent.path.corners;
            return corners == null || corners.Length <= 2;
        }

        /// <summary>Мгновенная остановка (посадка в транспорт, телепорт и т.п.).</summary>
        public void Halt() => speed = 0f;
    }
}
