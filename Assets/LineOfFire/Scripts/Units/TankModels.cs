using UnityEngine;

namespace LineOfFire.Units
{
    /// <summary>
    /// Модель танка T-80BVM ("T-80BVM Main Battle Tank" by Jeyhun1985, CC-BY-4.0, см. license.txt рядом с моделью).
    /// Префаб Resources/Models/T80/T80_Split готовит редакторский скрипт TankModelBuilder:
    /// T80 → Hull → Turret → Gun → Muzzle. Размер настоящий, в метрах; смотрит вдоль +Z.
    /// Если префаба нет, возвращается null и фабрика рисует танк коробками.
    /// </summary>
    public static class TankModels
    {
        const string ResourcePath = "Models/T80/T80_Split";

        /// <summary>Оттенок цвета игрока на броне.</summary>
        const float TeamTint = 0.35f;
        const float TeamTintBoost = 1.6f;

        static readonly int BaseColorId = Shader.PropertyToID("baseColorFactor");
        static readonly int EmissiveId = Shader.PropertyToID("emissiveFactor");

        static GameObject prefab;
        static bool loadAttempted;

        public static bool Available => Load() != null;

        static GameObject Load()
        {
            if (prefab == null && !loadAttempted)
            {
                loadAttempted = true;
                prefab = Resources.Load<GameObject>(ResourcePath);
                if (prefab == null)
                    Debug.LogWarning($"[Line of Fire] Модель танка не найдена (Resources/{ResourcePath}). Танк будет коробками.");
            }
            return prefab;
        }

        /// <summary>Модель танка с аниматором, в оттенке цвета игрока.</summary>
        public static GameObject Create(Color teamColor)
        {
            GameObject source = Load();
            if (source == null) return null;
            GameObject model = Object.Instantiate(source);
            model.name = "TankModel";
            Tint(model, Color.Lerp(Color.white, teamColor * TeamTintBoost, TeamTint));
            model.AddComponent<TankAnimator>();
            return model;
        }

        /// <summary>Сгоревший остов: та же модель, почти чёрная, без анимации.</summary>
        public static GameObject CreateWreck(Quaternion turretLocalRotation, Quaternion gunLocalRotation)
        {
            GameObject source = Load();
            if (source == null) return null;
            GameObject model = Object.Instantiate(source);
            model.name = "TankWreck";
            Tint(model, new Color(0.07f, 0.065f, 0.06f), true);
            Transform turret = model.transform.Find("Hull/Turret");
            if (turret != null)
            {
                turret.localRotation = turretLocalRotation;
                Transform gun = turret.Find("Gun");
                if (gun != null) gun.localRotation = gunLocalRotation * Quaternion.Euler(6f, 0f, 0f); // ствол поник
            }
            return model;
        }

        public static void Tint(GameObject model, Color multiplier, bool noGlow = false)
        {
            var block = new MaterialPropertyBlock();
            foreach (var r in model.GetComponentsInChildren<MeshRenderer>(true))
            {
                var mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    if (mats[i] == null || !mats[i].HasProperty(BaseColorId)) continue;
                    r.GetPropertyBlock(block, i);
                    block.SetColor(BaseColorId, mats[i].GetColor(BaseColorId) * multiplier);
                    if (noGlow && mats[i].HasProperty(EmissiveId)) block.SetColor(EmissiveId, Color.black);
                    r.SetPropertyBlock(block, i);
                }
            }
        }
    }
}
