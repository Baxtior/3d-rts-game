using UnityEditor;

namespace LineOfFire.EditorTools
{
    /// <summary>Импорт текстур земли (Resources/Textures/Ground): повтор, анизотропия, карта нормалей и ARM в линейном цвете.</summary>
    public class GroundTextureImport : AssetPostprocessor
    {
        const string Folder = "Assets/LineOfFire/Resources/Textures/Ground/";

        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(Folder)) return;
            var importer = (TextureImporter)assetImporter;
            importer.wrapMode = UnityEngine.TextureWrapMode.Repeat;
            importer.anisoLevel = 8;
            importer.maxTextureSize = 2048;
            importer.mipmapEnabled = true;
            if (assetPath.Contains("_Normal")) importer.textureType = TextureImporterType.NormalMap;
            else if (assetPath.Contains("_ARM")) importer.sRGBTexture = false;
        }
    }
}
