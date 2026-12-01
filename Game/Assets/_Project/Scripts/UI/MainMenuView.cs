using System.Collections;
using LastStand.Audio;
using LastStand.Core;
using LastStand.Match;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace LastStand.UI
{
    /// <summary>
    /// Стартовое меню: «Играть» → выбор героя → загрузка карты с затемнением; настройки; авторы; выход.
    /// Esc возвращает на главную колонку, Enter — дальше (к выбору героя / в бой).
    /// </summary>
    public sealed class MainMenuView : MonoBehaviour
    {
        [Header("Панели")]
        [SerializeField] private CanvasGroup mainGroup;
        [SerializeField] private HeroSelectView heroSelect;
        [SerializeField] private SettingsView settingsView;
        [SerializeField] private CanvasGroup creditsGroup;
        [SerializeField] private CanvasGroup fade;
        [SerializeField] private TMP_Text loadingText;

        [Header("Кнопки")]
        [SerializeField] private Button play;
        [SerializeField] private Button settings;
        [SerializeField] private Button credits;
        [SerializeField] private Button quit;
        [SerializeField] private Button creditsBack;

        [Header("Звук")]
        [SerializeField] private AudioLibrary audioLibrary;

        private CanvasGroup current;
        private Coroutine switching;
        private bool loading;

        private void Awake()
        {
            Time.timeScale = 1f;
            GamePause.Set(false);
            foreach (CanvasGroup g in new[] { heroSelect.Group, settingsView.Group, creditsGroup })
                SetVisible(g, false, instant: true);
            SetVisible(mainGroup, true, instant: true);
            current = mainGroup;
            fade.alpha = 1f;
            fade.blocksRaycasts = true;
            if (loadingText != null) loadingText.alpha = 0f;

            play.onClick.AddListener(() => Open(heroSelect.Group));
            settings.onClick.AddListener(() => Open(settingsView.Group));
            credits.onClick.AddListener(() => Open(creditsGroup));
            quit.onClick.AddListener(Quit);
            creditsBack.onClick.AddListener(() => Open(mainGroup));
            settingsView.BackButton.onClick.AddListener(() => Open(mainGroup));
            heroSelect.BackButton.onClick.AddListener(() => Open(mainGroup));
            heroSelect.LockInButton.onClick.AddListener(StartMatch);
        }

        private void Start() => StartCoroutine(FadeTo(0f, 0.8f));

        private void Update()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null || loading || KeyBindings.BlocksInput)
                return;
            if (kb.escapeKey.wasPressedThisFrame && current != mainGroup)
                Open(mainGroup);
            else if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame)
            {
                if (current == mainGroup) Open(heroSelect.Group);
                else if (current == heroSelect.Group) StartMatch();
            }
        }

        private void OnDisable() => GameSettings.Save();

        // ---------- Навигация ----------

        private void Open(CanvasGroup target)
        {
            if (loading || target == current)
                return;
            Click();
            // Быстрый повторный переход (двойной клик, Esc сразу после Enter): прерываем прошлую анимацию,
            // иначе её завершение выключит панель, которая уже снова стала текущей.
            if (switching != null)
            {
                StopCoroutine(switching);
                SnapTo(current);
            }
            switching = StartCoroutine(Switch(current, target));
            current = target;
        }

        /// <summary>Мгновенно показывает одну панель и скрывает остальные.</summary>
        private void SnapTo(CanvasGroup visible)
        {
            foreach (CanvasGroup g in new[] { mainGroup, heroSelect.Group, settingsView.Group, creditsGroup })
            {
                SetVisible(g, g == visible, instant: true);
                g.transform.localScale = Vector3.one;
            }
        }

        private IEnumerator Switch(CanvasGroup from, CanvasGroup to)
        {
            SetVisible(from, false, instant: false);
            to.gameObject.SetActive(true);
            to.interactable = to.blocksRaycasts = true;
            for (float t = 0f; t < 1f; t += Time.unscaledDeltaTime / 0.18f)
            {
                from.alpha = Mathf.Min(from.alpha, 1f - t);
                to.alpha = t;
                to.transform.localScale = Vector3.one * Mathf.Lerp(0.97f, 1f, t);
                yield return null;
            }
            from.alpha = 0f;
            from.gameObject.SetActive(false);
            to.alpha = 1f;
            to.transform.localScale = Vector3.one;
            switching = null;
        }

        private static void SetVisible(CanvasGroup g, bool visible, bool instant)
        {
            g.interactable = g.blocksRaycasts = visible;
            if (instant)
            {
                g.alpha = visible ? 1f : 0f;
                g.gameObject.SetActive(visible);
            }
        }

        // ---------- Действия ----------

        private void StartMatch()
        {
            if (loading || !heroSelect.Confirm())
                return;
            loading = true;
            Click();
            StartCoroutine(LoadMatch());
        }

        private IEnumerator LoadMatch()
        {
            current.interactable = false;
            // Экран загрузки сам закрывает меню, грузит карту и ждёт готовности матча.
            if (LoadingScreen.Load(SceneNames.Map))
                yield break;
            yield return FadeTo(1f, 0.5f);
            AsyncOperation op = SceneManager.LoadSceneAsync(SceneNames.Map);
            if (op == null)
            {
                Debug.LogError($"[Menu] Сцена {SceneNames.Map} не добавлена в Build Settings.");
                loading = false;
                yield return FadeTo(0f, 0.3f);
                current.interactable = true;
                yield break;
            }
            while (!op.isDone)
            {
                if (loadingText != null)
                {
                    loadingText.alpha = 1f;
                    loadingText.SetText("LOADING  {0:0}%", Mathf.Clamp01(op.progress / 0.9f) * 100f);
                }
                yield return null;
            }
        }

        private void Quit()
        {
            Click();
            GameSettings.Save();
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private IEnumerator FadeTo(float target, float duration)
        {
            fade.blocksRaycasts = true;
            float start = fade.alpha;
            for (float t = 0f; t < 1f; t += Time.unscaledDeltaTime / duration)
            {
                fade.alpha = Mathf.Lerp(start, target, t * t * (3f - 2f * t));
                yield return null;
            }
            fade.alpha = target;
            fade.blocksRaycasts = target > 0.01f;
        }

        private void Click()
        {
            if (audioLibrary != null)
                GameAudio.Play2D(audioLibrary.uiClick, 0.6f);
        }
    }
}
