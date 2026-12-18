using System.IO;
using System.Linq;
using LineOfFire.Bootstrap;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace LineOfFire.EditorTools
{
    /// <summary>
    /// Меню "Line of Fire → Create Test Battle Scene": создаёт сцену с загрузчиком тестового боя,
    /// сохраняет её и добавляет в Build Settings.
    /// </summary>
    public static class CreateTestSceneMenu
    {
        const string SceneFolder = "Assets/LineOfFire/Scenes";
        const string ScenePath = SceneFolder + "/TestBattle.unity";

        [MenuItem("Line of Fire/Create Test Battle Scene")]
        static void CreateTestScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;

            var scene = EditorSceneManager.NewScene(NewSceneSetup.DefaultGameObjects, NewSceneMode.Single);
            new GameObject("TestBattleBootstrap").AddComponent<TestBattleBootstrap>();

            Directory.CreateDirectory(SceneFolder);
            EditorSceneManager.SaveScene(scene, ScenePath);

            var scenes = EditorBuildSettings.scenes.ToList();
            if (!scenes.Any(s => s.path == ScenePath))
            {
                scenes.Insert(0, new EditorBuildSettingsScene(ScenePath, true));
                EditorBuildSettings.scenes = scenes.ToArray();
            }

            AssetDatabase.Refresh();
            Debug.Log($"[Line of Fire] Сцена создана: {ScenePath}. Нажми Play.");
        }
    }
}
