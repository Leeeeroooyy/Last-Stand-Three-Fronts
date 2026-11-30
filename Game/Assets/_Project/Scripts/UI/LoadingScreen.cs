using System;
using System.Collections;
using LastStand.Core;
using LastStand.Heroes;
using LastStand.Match;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace LastStand.UI
{
    /// <summary>
    /// Экран загрузки между меню и матчем. Префаб лежит в Resources и переживает смену сцены:
    /// закрывает старую сцену, грузит новую в фоне, ждёт, пока матч действительно готов (герой создан,
    /// первые тяжёлые кадры прошли), и только потом плавно исчезает — без чёрных кадров и рывков.
    /// </summary>
    public sealed class LoadingScreen : MonoBehaviour
    {
        private const string ResourcePath = "LoadingScreen";

        [SerializeField] private CanvasGroup group;
        [SerializeField] private RawImage background;
        [SerializeField] private GameObject heroBlock;
        [SerializeField] private Image portrait;
        [SerializeField] private TMP_Text heroName;
        [SerializeField] private TMP_Text heroTitle;
        [SerializeField] private TMP_Text heading;
        [SerializeField] private TMP_Text tip;
        [SerializeField] private RectTransform barFill;
        [SerializeField] private TMP_Text percent;

        [Header("Время")]
        [SerializeField] private float fadeIn = 0.35f;
        [SerializeField] private float fadeOut = 0.55f;
        [Tooltip("Минимум на экране, чтобы быстрая загрузка не мелькала.")]
        [SerializeField] private float minShow = 1.6f;
        [Tooltip("Сколько ждать готовности матча после загрузки сцены.")]
        [SerializeField] private float readyTimeout = 8f;

        private float shown;
        private Rect baseUv;

        public static bool IsLoading { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => IsLoading = false;

        /// <summary>Загрузить сцену через экран загрузки. false — экрана нет или сцена недоступна (вызывающий грузит сам).</summary>
        public static bool Load(string sceneName) =>
            Application.CanStreamedLevelBeLoaded(sceneName) &&
            Begin(() => SceneManager.LoadSceneAsync(sceneName), sceneName == SceneNames.Map);

        public static bool Load(int buildIndex) =>
            buildIndex >= 0 &&
            Begin(() => SceneManager.LoadSceneAsync(buildIndex), SceneUtility.GetScenePathByBuildIndex(buildIndex).EndsWith($"/{SceneNames.Map}.unity"));

        private static bool Begin(Func<AsyncOperation> start, bool toMatch)
        {
            if (IsLoading)
                return true;
            var prefab = Resources.Load<LoadingScreen>(ResourcePath);
            if (prefab == null)
                return false;
            LoadingScreen screen = Instantiate(prefab);
            screen.name = "LoadingScreen";
            DontDestroyOnLoad(screen.gameObject);
            screen.StartCoroutine(screen.Run(start, toMatch));
            return true;
        }

        // ---------- Последовательность ----------

        private IEnumerator Run(Func<AsyncOperation> start, bool toMatch)
        {
            IsLoading = true;
            Setup(toMatch);
            group.alpha = 0f;
            group.blocksRaycasts = true;
            SetProgress(0f);
            yield return Fade(1f, fadeIn);

            float t0 = Time.realtimeSinceStartup;
            AsyncOperation op = start();
            if (op == null)
            {
                Debug.LogError("[Loading] Сцена не загружается — проверьте Build Settings.");
                yield return Finish();
                yield break;
            }

            // Загружаем в фоне, но не активируем, пока экран не провисел минимум minShow.
            op.allowSceneActivation = false;
            while (op.progress < 0.9f || Time.realtimeSinceStartup - t0 < minShow)
            {
                SetProgress(Mathf.Clamp01(op.progress / 0.9f) * 0.8f);
                yield return null;
            }
            SetProgress(0.85f);
            op.allowSceneActivation = true;
            while (!op.isDone)
                yield return null;

            // Матч готов, когда создан герой игрока; затем пропускаем несколько кадров — в них компиляция шейдеров и прогрев.
            if (toMatch)
            {
                float t1 = Time.realtimeSinceStartup;
                while (Time.realtimeSinceStartup - t1 < readyTimeout &&
                       (MatchManager.Instance == null || MatchManager.Instance.PlayerHero == null))
                {
                    SetProgress(Mathf.Lerp(0.85f, 0.95f, (Time.realtimeSinceStartup - t1) / 2f));
                    yield return null;
                }
            }
            for (int i = 0; i < 4; i++)
                yield return null;
            SetProgress(1f);
            yield return new WaitForSecondsRealtime(0.2f);
            yield return Finish();
        }

        private IEnumerator Finish()
        {
            group.blocksRaycasts = false;
            yield return Fade(0f, fadeOut);
            IsLoading = false;
            Destroy(gameObject);
        }

        private IEnumerator Fade(float target, float duration)
        {
            float from = group.alpha;
            for (float t = 0f; t < 1f; t += Time.unscaledDeltaTime / Mathf.Max(0.01f, duration))
            {
                group.alpha = Mathf.Lerp(from, target, t * t * (3f - 2f * t));
                yield return null;
            }
            group.alpha = target;
        }

        private void SetProgress(float p)
        {
            shown = Mathf.Max(shown, Mathf.Clamp01(p));
            if (barFill != null)
                barFill.anchorMax = new Vector2(shown, 1f);
            if (percent != null)
                percent.SetText("LOADING  {0:0}%", shown * 100f);
        }

        // ---------- Содержимое ----------

        private void Setup(bool toMatch)
        {
            if (background != null)
                baseUv = background.uvRect;

            HeroDefinition hero = toMatch ? MatchSetup.SelectedHero : null;
            if (heroBlock != null)
                heroBlock.SetActive(hero != null);
            if (hero != null)
            {
                Sprite art = hero.portrait != null ? hero.portrait : hero.cardPortrait;
                if (portrait != null)
                {
                    portrait.sprite = art;
                    portrait.enabled = art != null;
                }
                if (heroName != null) heroName.SetText(hero.heroName.ToUpperInvariant());
                if (heroTitle != null) heroTitle.SetText(hero.title.ToUpperInvariant());
            }

            if (heading != null)
                heading.SetText(toMatch ? "THE FRONTS ARE FORMING" : "RETURNING TO THE CITADEL");
            if (tip != null)
            {
                string[] tips = Tips();
                tip.SetText(tips[UnityEngine.Random.Range(0, tips.Length)]);
            }
        }

        private static string[] Tips() => new[]
        {
            "Land the last hit on enemy creeps to earn gold: 33-40 for melee, 50-57 for ranged.",
            "Hold CTRL and press an ability key to learn the ability with a skill point.",
            $"Press {KeyBindings.Label(GameAction.AttackMove)} and left-click the ground to attack-move: your hero fights everything on the way.",
            $"Press {KeyBindings.Label(GameAction.Shop)} to browse the shop. Items are bought at your base shop or fountain.",
            $"Hold {KeyBindings.Label(GameAction.CenterCamera)} to keep the camera on your hero.",
            "ALT + left-click on the minimap pings a spot for your team.",
            "Every hotkey can be changed in SETTINGS  ·  CONTROLS.",
            $"Press {KeyBindings.Label(GameAction.Hold)} to hold position: your hero attacks only what comes into range."
        };

        private void Update()
        {
            // Медленный дрейф фона, чтобы экран не выглядел застывшим.
            if (background == null)
                return;
            float t = Time.unscaledTime;
            Rect uv = baseUv;
            uv.x += Mathf.Sin(t * 0.05f) * 0.03f;
            uv.y += Mathf.Cos(t * 0.04f) * 0.03f;
            background.uvRect = uv;
        }
    }
}
