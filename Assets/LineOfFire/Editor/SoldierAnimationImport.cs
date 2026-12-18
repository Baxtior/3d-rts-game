using System.IO;
using UnityEditor;
using UnityEngine;

namespace LineOfFire.EditorTools
{
    /// <summary>
    /// Настройки импорта анимаций солдат (Mixamo, "FBX for Unity", без модели) из
    /// Resources/Animations/Soldier: Humanoid-риг, клипы на месте (без смещения корня),
    /// циклы для стойки, ходьбы, бега, стрельбы, приседа и ползания.
    /// Ходьба взята из "Rifle Walk To Stop": из неё вырезан один цикл шагов (WalkCycle ниже).
    /// </summary>
    public class SoldierAnimationImport : AssetPostprocessor
    {
        public const string Folder = "Assets/LineOfFire/Resources/Animations/Soldier/";

        /// <summary>Кадры одного цикла ходьбы в "Rifle Walk To Stop" (30 кадров/с).</summary>
        public static readonly Vector2 WalkCycle = new Vector2(0f, 84f);

        bool Ours => assetPath.StartsWith(Folder) && assetPath.EndsWith(".fbx");

        void OnPreprocessModel()
        {
            if (!Ours) return;
            var importer = (ModelImporter)assetImporter;
            importer.animationType = ModelImporterAnimationType.Human;
            importer.avatarSetup = ModelImporterAvatarSetup.CreateFromThisModel;
            importer.materialImportMode = ModelImporterMaterialImportMode.None;
            importer.importAnimation = true;
            importer.importBlendShapes = false;
            importer.importCameras = false;
            importer.importLights = false;
        }

        void OnPreprocessAnimation()
        {
            if (!Ours) return;
            var importer = (ModelImporter)assetImporter;
            string name = Path.GetFileNameWithoutExtension(assetPath);
            var clips = importer.defaultClipAnimations;
            foreach (var clip in clips)
            {
                clip.name = name;
                bool death = name == "Death";
                clip.loopTime = !death;
                clip.lockRootRotation = true;        // поворот задаёт игра
                clip.keepOriginalOrientation = true;
                clip.lockRootPositionXZ = true;      // на месте: двигает NavMeshAgent
                clip.keepOriginalPositionXZ = false;
                clip.lockRootHeightY = true;
                clip.keepOriginalPositionY = death || name == "Crawl" || name == "Crouch";
                clip.heightFromFeet = !clip.keepOriginalPositionY;
                if (name == "Walk")
                {
                    clip.firstFrame = WalkCycle.x;
                    clip.lastFrame = WalkCycle.y;
                }
            }
            importer.clipAnimations = clips;
        }
    }
}
