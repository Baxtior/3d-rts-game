using LineOfFire.Core;
using LineOfFire.Units;
using UnityEngine;
using UnityEngine.AI;

namespace LineOfFire.Combat
{
    /// <summary>
    /// Остов уничтоженной машины. Остаётся на поле боя, перекрывает проезд
    /// и служит тяжёлым укрытием для пехоты — как в настоящем бою.
    /// </summary>
    public static class Wreck
    {
        static readonly Color WreckColor = new Color(0.12f, 0.11f, 0.1f);

        public static void Spawn(Unit vehicle)
        {
            Transform t = vehicle.transform;
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = $"Wreck_{vehicle.DisplayName}";
            go.transform.position = t.position + Vector3.up * 0.9f;
            go.transform.rotation = t.rotation * Quaternion.Euler(0f, 0f, 4f);
            go.transform.localScale = new Vector3(2.6f, 1.8f, 6.3f);
            go.GetComponent<Renderer>().sharedMaterial = Materials.Get(WreckColor);

            // У танка и БТР с моделью остов — та же модель, сгоревшая, с башней в последнем положении.
            var tank = vehicle.GetComponentInChildren<TankAnimator>();
            if (tank != null)
            {
                GameObject burnt = tank.WreckFactory != null
                    ? tank.WreckFactory(tank.TurretLocalRotation, tank.GunLocalRotation)
                    : TankModels.CreateWreck(tank.TurretLocalRotation, tank.GunLocalRotation);
                if (burnt != null)
                {
                    burnt.transform.SetPositionAndRotation(t.position, t.rotation * Quaternion.Euler(0f, 0f, 2f));
                    go.GetComponent<Renderer>().enabled = false;
                    // Коробка остаётся невидимым препятствием и укрытием; модель живёт и исчезает вместе с ней.
                    go.AddComponent<DestroyWith>().Init(burnt);
                }
            }

            // Вырезает проход в навигационной сетке без пересборки всей карты.
            var obstacle = go.AddComponent<NavMeshObstacle>();
            obstacle.shape = NavMeshObstacleShape.Box;
            obstacle.size = Vector3.one;
            obstacle.carving = true;

            var cover = go.AddComponent<CoverObject>();
            cover.SetType(CoverType.Heavy);
            Physics.SyncTransforms();
            CoverPoints.Add(cover);
        }

        static readonly Color RuinsColor = new Color(0.28f, 0.26f, 0.24f);

        /// <summary>
        /// Развалины уничтоженной постройки: низкая груда обломков на её месте.
        /// Видно, что здание разрушено; за обломками можно укрыться; на этом месте нельзя строить, пока их не уберут.
        /// </summary>
        public static void SpawnRuins(Unit structure)
        {
            Vector3 size = structure.Definition.footprint;
            var ruinSize = new Vector3(size.x * 0.9f, 1.3f, size.z * 0.9f);
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = $"Ruins_{structure.DisplayName}";
            go.transform.position = structure.transform.position + Vector3.up * (ruinSize.y / 2f);
            go.transform.rotation = structure.transform.rotation;
            go.transform.localScale = ruinSize;
            go.GetComponent<Renderer>().sharedMaterial = Materials.Get(RuinsColor);

            var obstacle = go.AddComponent<NavMeshObstacle>();
            obstacle.shape = NavMeshObstacleShape.Box;
            obstacle.size = Vector3.one;
            obstacle.carving = true;

            var cover = go.AddComponent<CoverObject>();
            cover.SetType(CoverType.Heavy);
            Physics.SyncTransforms();
            CoverPoints.Add(cover);
        }
    }

    /// <summary>Уничтожает связанный объект вместе с этим (модель остова вместе с невидимой коробкой).</summary>
    public class DestroyWith : MonoBehaviour
    {
        GameObject other;
        public void Init(GameObject o) => other = o;
        void OnDestroy() { if (other != null) Destroy(other); }
    }
}
