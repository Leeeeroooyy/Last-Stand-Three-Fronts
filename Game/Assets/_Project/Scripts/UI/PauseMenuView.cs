using LastStand.Audio;
using LastStand.Core;
using LastStand.Match;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace LastStand.UI
{
    /// <summary>Меню паузы в матче (Esc): продолжить, настройки, выход в меню, выход из игры.</summary>
    public sealed class PauseMenuView : MonoBehaviour
    {
        [SerializeField] private CanvasGroup group;
        [SerializeField] private SettingsView settings;
        [SerializeField] private Button resume;
        [SerializeField] private Button settingsButton;
        [SerializeField] private Button mainMenu;
        [SerializeField] private Button quit;
        [SerializeField] private AudioLibrary audioLibrary;

        private int openedFrame = -1;

        public bool IsOpen => group.gameObject.activeSelf || settings.gameObject.activeSelf;

        private void Awake()
        {
            Show(group, false);
            Show(settings.Group, false);
            resume.onClick.AddListener(Close);
            settingsButton.onClick.AddListener(() =>
            {
                Click();
                Show(group, false);
                Show(settings.Group, true);
            });
            settings.BackButton.onClick.AddListener(() =>
            {
                Click();
                Show(settings.Group, false);
                Show(group, true);
            });
            mainMenu.onClick.AddListener(() =>
            {
                Click();
                GamePause.Set(false);
                if (MatchManager.Instance != null) MatchManager.Instance.ExitToMenu();
            });
            quit.onClick.AddListener(() =>
            {
                GameSettings.Save();
#if UNITY_EDITOR
                UnityEditor.EditorApplication.isPlaying = false;
#else
                Application.Quit();
#endif
            });
        }

        private void OnEnable() => GamePause.ToggleRequested += Toggle;

        private void OnDisable()
        {
            GamePause.ToggleRequested -= Toggle;
            GamePause.Set(false);
        }

        private void Update()
        {
            // Пока открыто меню, PlayerCommander не читает ввод — Esc обрабатываем здесь.
            Keyboard kb = Keyboard.current;
            if (IsOpen && kb != null && kb.escapeKey.wasPressedThisFrame && Time.frameCount != openedFrame && !KeyBindings.BlocksInput)
                Toggle();
        }

        public void Toggle()
        {
            if (settings.gameObject.activeSelf)
            {
                Show(settings.Group, false);
                Show(group, true);
                Click();
                return;
            }
            if (IsOpen) Close();
            else Open();
        }

        public void Open()
        {
            MatchManager match = MatchManager.Instance;
            if (match != null && match.Phase == MatchPhase.Ended)
                return;
            openedFrame = Time.frameCount;
            GamePause.Set(true);
            Show(group, true);
            Click();
        }

        public void Close()
        {
            Show(group, false);
            Show(settings.Group, false);
            GamePause.Set(false);
            Click();
        }

        private static void Show(CanvasGroup g, bool visible)
        {
            g.gameObject.SetActive(visible);
            g.alpha = visible ? 1f : 0f;
            g.interactable = g.blocksRaycasts = visible;
        }

        private void Click()
        {
            if (audioLibrary != null)
                GameAudio.Play2D(audioLibrary.uiClick, 0.6f);
        }
    }
}
