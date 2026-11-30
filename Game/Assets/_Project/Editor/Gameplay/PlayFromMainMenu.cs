using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

namespace LastStand.EditorTools.Gameplay
{
    /// <summary>
    /// Кнопка Play в редакторе запускает игру со стартового меню (как в сборке), какая бы сцена ни была открыта.
    /// Переключается пунктом «Last Stand/Play From Main Menu» (по умолчанию включено, хранится в EditorPrefs).
    /// Выключено — Play запускает открытую сцену, как обычно (например, карту для быстрой проверки матча).
    /// </summary>
    [InitializeOnLoad]
    public static class PlayFromMainMenu
    {
        private const string MenuPath = "Last Stand/Play From Main Menu";
        private const string PrefKey = "LastStand.PlayFromMainMenu";

        private static bool warned;

        static PlayFromMainMenu()
        {
            // AssetDatabase и меню могут быть ещё не готовы в момент загрузки скриптов — применяем на следующем тике.
            EditorApplication.delayCall += Apply;
            // Сцену меню пересобирает MainMenuSceneBuilder — обновляем ссылку после изменений проекта.
            EditorApplication.projectChanged += Apply;
        }

        /// <summary>Запускать ли Play со сцены стартового меню.</summary>
        public static bool Enabled
        {
            get => EditorPrefs.GetBool(PrefKey, true);
            set
            {
                EditorPrefs.SetBool(PrefKey, value);
                Apply();
            }
        }

        [MenuItem(MenuPath, priority = 41)]
        private static void Toggle() => Enabled = !Enabled;

        [MenuItem(MenuPath, true)]
        private static bool ToggleValidate()
        {
            Menu.SetChecked(MenuPath, Enabled);
            return true;
        }

        private static void Apply()
        {
            Menu.SetChecked(MenuPath, Enabled);
            if (!Enabled)
            {
                EditorSceneManager.playModeStartScene = null;
                return;
            }

            var scene = AssetDatabase.LoadAssetAtPath<SceneAsset>(MainMenuSceneBuilder.ScenePath);
            if (scene == null && !warned)
            {
                warned = true;
                Debug.LogWarning($"[PlayFromMainMenu] Сцена меню не найдена: {MainMenuSceneBuilder.ScenePath}. " +
                                 "Play запустит открытую сцену. Соберите меню: Last Stand/Menu/Build Main Menu Scene.");
            }
            EditorSceneManager.playModeStartScene = scene;
        }
    }
}
