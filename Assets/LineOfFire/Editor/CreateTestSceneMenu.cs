using System.IO;
using System.Linq;
using LineOfFire.Bootstrap;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace LineOfFire.EditorTools
{
    /// <summary>
    /// Сцена тестового боя. При первом открытии проекта создаётся и открывается сама,
    /// так что остаётся только нажать Play. Пересоздать её можно через меню
    /// "Line of Fire → Create Test Battle Scene".
    /// </summary>
    [InitializeOnLoad]
    public static class CreateTestSceneMenu
    {
        const string SceneFolder = "Assets/LineOfFire/Scenes";
        const string ScenePath = SceneFolder + "/TestBattle.unity";
        const string SessionKey = "LineOfFire.TestSceneChecked";

        static CreateTestSceneMenu()
        {
            // Проверяем один раз за запуск редактора, после того как он полностью загрузился.
            if (SessionState.GetBool(SessionKey, false)) return;
            SessionState.SetBool(SessionKey, true);
            EditorApplication.delayCall += OpenOrCreateOnFirstLaunch;
        }

        static void OpenOrCreateOnFirstLaunch()
        {
            if (EditorApplication.isPlayingOrWillChangePlaymode) return;

            bool exists = File.Exists(ScenePath);
            if (!exists)
            {
                CreateScene();
                return;
            }

            // Если открыта пустая безымянная сцена — открываем тестовый бой.
            var active = EditorSceneManager.GetActiveScene();
            if (string.IsNullOrEmpty(active.path) && !active.isDirty)
                EditorSceneManager.OpenScene(ScenePath);
        }

        [MenuItem("Line of Fire/Create Test Battle Scene")]
        static void CreateTestScene()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo()) return;
            CreateScene();
        }

        [MenuItem("Line of Fire/Open Test Battle Scene")]
        static void OpenTestScene()
        {
            if (!File.Exists(ScenePath))
            {
                CreateTestScene();
                return;
            }
            if (EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                EditorSceneManager.OpenScene(ScenePath);
        }

        static void CreateScene()
        {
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
            Debug.Log($"[Line of Fire] Сцена тестового боя готова: {ScenePath}. Нажми Play.");
        }
    }
}
