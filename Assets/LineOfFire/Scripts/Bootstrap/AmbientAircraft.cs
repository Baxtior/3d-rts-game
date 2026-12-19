using LineOfFire.Units;
using UnityEngine;

namespace LineOfFire.Bootstrap
{
    /// <summary>
    /// Ничьи самолёты для атмосферы: облетают карту по вытянутым петлям на малой высоте
    /// (чуть выше вертолётов), с креном в поворотах. Юнитами не являются: их нельзя выбрать,
    /// они не стреляют и не получают урон. Полёт зависит только от времени боя.
    /// </summary>
    public class AmbientAircraft : MonoBehaviour
    {
        struct Route
        {
            public Vector3 center;
            public float radiusX, radiusZ, height, speed, phase, direction;
        }

        Transform[] planes;
        Route[] routes;
        float time;

        public void Init(float mapHalfSize)
        {
            float r = mapHalfSize;
            routes = new[]
            {
                new Route { center = new Vector3(0f, 0f, 0f), radiusX = r * 0.75f, radiusZ = r * 0.55f,
                            height = 34f, speed = 70f, phase = 0f, direction = 1f },
                new Route { center = new Vector3(r * 0.15f, 0f, -r * 0.1f), radiusX = r * 0.45f, radiusZ = r * 0.8f,
                            height = 40f, speed = 80f, phase = 2.2f, direction = -1f },
                new Route { center = new Vector3(-r * 0.2f, 0f, r * 0.15f), radiusX = r * 0.6f, radiusZ = r * 0.4f,
                            height = 37f, speed = 65f, phase = 4.1f, direction = 1f },
            };
            planes = new Transform[routes.Length];
            for (int i = 0; i < routes.Length; i++)
            {
                GameObject model = AircraftModels.Create();
                if (model == null) { enabled = false; return; }
                model.transform.SetParent(transform, false);
                planes[i] = model.transform;
            }
            Place();
        }

        void Update()
        {
            if (planes == null) return;
            time += Time.deltaTime;
            Place();
        }

        void Place()
        {
            for (int i = 0; i < routes.Length; i++)
            {
                if (planes[i] == null) continue;
                Route route = routes[i];
                // Угол на эллипсе меняется так, чтобы скорость была примерно постоянной.
                float meanRadius = (route.radiusX + route.radiusZ) * 0.5f;
                float angle = route.phase + route.direction * time * route.speed / meanRadius;
                Vector3 p = Point(route, angle);
                Vector3 ahead = Point(route, angle + route.direction * 0.02f);
                Vector3 further = Point(route, angle + route.direction * 0.04f);
                Vector3 forward = (ahead - p).normalized;
                Vector3 nextForward = (further - ahead).normalized;

                // Крен по кривизне: чем круче поворот, тем сильнее; влево — левым крылом вниз.
                float turn = Vector3.SignedAngle(forward, nextForward, Vector3.up) * Mathf.Deg2Rad;
                float distance = Vector3.Distance(p, ahead);
                float yawRate = distance > 0.01f ? turn / distance * route.speed : 0f;
                float bank = Mathf.Clamp(Mathf.Atan(route.speed * yawRate / 9.81f) * Mathf.Rad2Deg, -40f, 40f);

                Transform plane = planes[i];
                plane.position = p + Vector3.up * (route.height + Mathf.Sin(time * 0.4f + route.phase) * 2f);
                plane.rotation = Quaternion.LookRotation(forward, Vector3.up) * Quaternion.Euler(0f, 0f, -bank);
            }
        }

        static Vector3 Point(Route route, float angle) =>
            route.center + new Vector3(Mathf.Cos(angle) * route.radiusX, 0f, Mathf.Sin(angle) * route.radiusZ);
    }
}
