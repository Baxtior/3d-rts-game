using UnityEditor;

namespace LineOfFire.EditorTools
{
    /// <summary>
    /// Текстуры моделей (Resources/Models) не больше 1024 и сжатые: с высоты RTS-камеры больше не видно,
    /// а памяти и FPS это экономит. Правило для всех моделей проекта.
    /// </summary>
    public class ModelTextureImport : AssetPostprocessor
    {
        public const string Folder = "Assets/LineOfFire/Resources/Models/";
        public const int MaxSize = 1024;

        void OnPreprocessTexture()
        {
            if (!assetPath.StartsWith(Folder)) return;
            var importer = (TextureImporter)assetImporter;
            if (importer.maxTextureSize > MaxSize) importer.maxTextureSize = MaxSize;
            importer.textureCompression = TextureImporterCompression.Compressed;
            importer.mipmapEnabled = true;
        }
    }
}
