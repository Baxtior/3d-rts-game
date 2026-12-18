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
    }
}
