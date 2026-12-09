using System.Collections;
using LastStand.Audio;
using LastStand.Core;
using LastStand.Map;
using LastStand.Match;
using LastStand.Net;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace LastStand.UI
{
    /// <summary>
    /// Стартовое меню: «Играть» → выбор героя → загрузка карты с затемнением; настройки; авторы; выход.
    /// Сетевая игра: «Host game» (этот компьютер — сервер) и «Join by IP» → выбор героя → лобби 3×3
    /// (команды, смена героя) → хост начинает матч, все грузят карту.
    /// Кнопки сети, поле адреса и лобби создаются в коде по образцу кнопок меню (префаб не меняется).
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

        // Сеть
        private TMP_InputField addressField;
        private bool addressFocused;
        private bool connecting;
        private float connectDeadline;
        private const float ConnectTimeout = 15f;
        private LobbyView lobby;
        private bool inLobby;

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

            BuildNetworkControls();
            BuildLobby();
            play.onClick.AddListener(OpenSolo);
            settings.onClick.AddListener(() => Open(settingsView.Group));
            credits.onClick.AddListener(() => Open(creditsGroup));
            quit.onClick.AddListener(Quit);
            creditsBack.onClick.AddListener(() => Open(mainGroup));
            settingsView.BackButton.onClick.AddListener(() => Open(mainGroup));
            heroSelect.BackButton.onClick.AddListener(() => Open(inLobby ? lobby.Group : mainGroup));
            heroSelect.LockInButton.onClick.AddListener(StartMatch);
        }

        private void Start()
        {
            StartCoroutine(FadeTo(0f, 0.8f));
            // Вернулись из сетевой игры из-за обрыва — показываем почему.
            string reason = NetworkSession.TakeDisconnectReason();
            if (!string.IsNullOrEmpty(reason))
                ShowStatus($"DISCONNECTED: {reason.ToUpperInvariant()}");
        }

        private void OnDestroy()
        {
            NetworkSession.Connected -= OnNetConnected;
            NetworkSession.Disconnected -= OnNetDisconnected;
            NetworkSession.MatchStarting -= OnNetMatchStarting;
        }

        private void Update()
        {
            Keyboard kb = Keyboard.current;
            if (connecting)
            {
                if (Time.unscaledTime > connectDeadline)
                    FailConnect("NO ANSWER FROM HOST");
                else if (kb != null && kb.escapeKey.wasPressedThisFrame)
                    FailConnect("CANCELLED");
                return;
            }
            // Пока вводится адрес, Enter и Esc относятся к полю, а не к меню.
            bool typing = addressFocused || (addressField != null && addressField.isFocused);
            addressFocused = addressField != null && addressField.isFocused;
            if (kb == null || loading || KeyBindings.BlocksInput || typing)
                return;
            if (kb.escapeKey.wasPressedThisFrame && current != mainGroup)
            {
                if (current == lobby.Group) LeaveLobby();
                else Open(inLobby ? lobby.Group : mainGroup);
            }
            else if (kb.enterKey.wasPressedThisFrame || kb.numpadEnterKey.wasPressedThisFrame)
            {
                if (current == mainGroup) OpenSolo();
                else if (current == heroSelect.Group) StartMatch();
                else if (current == lobby.Group && NetworkSession.IsServer) StartLobbyMatch();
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
            foreach (CanvasGroup g in new[] { mainGroup, heroSelect.Group, settingsView.Group, creditsGroup, lobby.Group })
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
            // Уже в лобби: «Lock in» меняет героя и возвращает в лобби.
            if (inLobby)
            {
                if (MatchSetup.SelectedHero != null)
                    NetworkSession.RequestHero(MatchSetup.SelectedHero.heroName);
                Open(lobby.Group);
                return;
            }
            loading = true;
            Click();

            switch (MatchSetup.Mode)
            {
                case MatchMode.Host:
                    if (!NetworkSession.StartHost(MatchSetup.DefaultPort, out string hostError))
                    {
                        loading = false;
                        ShowStatus(hostError.ToUpperInvariant());
                        return;
                    }
                    loading = false;
                    EnterLobby();
                    break;

                case MatchMode.Client:
                    NetworkSession.Connected -= OnNetConnected;
                    NetworkSession.Disconnected -= OnNetDisconnected;
                    NetworkSession.MatchStarting -= OnNetMatchStarting;
                    NetworkSession.Connected += OnNetConnected;
                    NetworkSession.Disconnected += OnNetDisconnected;
                    NetworkSession.MatchStarting += OnNetMatchStarting;
                    if (!NetworkSession.StartClient(MatchSetup.JoinAddress, MatchSetup.SelectedHero.heroName,
                            string.Empty, out string joinError))
                    {
                        loading = false;
                        ShowStatus(joinError.ToUpperInvariant());
                        return;
                    }
                    connecting = true;
                    connectDeadline = Time.unscaledTime + ConnectTimeout;
                    current.interactable = false;
                    ShowStatus($"CONNECTING TO {MatchSetup.JoinAddress}...  (ESC — CANCEL)");
                    break;

                default:
                    MatchSetup.Mode = MatchMode.Offline;
                    StartCoroutine(LoadMatch());
                    break;
            }
        }

        // ---------- Сетевая игра ----------

        private void OpenSolo()
        {
            if (loading) return;
            MatchSetup.Mode = MatchMode.Offline;
            Open(heroSelect.Group);
        }

        private void OpenHost()
        {
            if (loading) return;
            MatchSetup.Mode = MatchMode.Host;
            ShowStatus($"HOST: PICK A HERO, THEN LOCK IN — PLAYERS GATHER IN THE LOBBY  ·  PORT {MatchSetup.DefaultPort}");
            Open(heroSelect.Group);
        }

        private void OpenJoin()
        {
            if (loading) return;
            string address = addressField != null ? addressField.text : MatchSetup.JoinAddress;
            if (!NetworkSession.TryParseAddress(address, out _, out _))
            {
                Click();
                ShowStatus("ENTER THE HOST'S IP ADDRESS, E.G. 192.168.1.20");
                if (addressField != null) addressField.ActivateInputField();
                return;
            }
            MatchSetup.JoinAddress = address.Trim();
            MatchSetup.Mode = MatchMode.Client;
            ShowStatus($"JOIN {MatchSetup.JoinAddress}: PICK A HERO, THEN LOCK IN");
            Open(heroSelect.Group);
        }

        private void OnNetConnected()
        {
            if (!connecting)
                return;
            connecting = false;
            loading = false;
            if (current != null) current.interactable = true;
            EnterLobby();
        }

        private void OnNetDisconnected(string reason)
        {
            string text = string.IsNullOrEmpty(reason) ? "CONNECTION FAILED" : reason.ToUpperInvariant();
            if (connecting)
            {
                FailConnect(text);
                return;
            }
            if (!inLobby || loading)
                return;
            // Хост закрыл лобби или связь пропала.
            inLobby = false;
            Open(mainGroup);
            ShowStatus($"DISCONNECTED: {text}");
        }

        /// <summary>Клиент: хост начал матч (или матч уже идёт, когда мы подключились) — грузим карту.</summary>
        private void OnNetMatchStarting()
        {
            if (loading || (!connecting && !inLobby))
                return;
            connecting = false;
            loading = true;
            if (loadingText != null) loadingText.alpha = 0f;
            StartCoroutine(LoadMatch());
        }

        // ---------- Лобби ----------

        private void BuildLobby()
        {
            if (lobby != null)
                return;
            // Рядом с экраном выбора героя: он во весь экран, лобби тоже.
            lobby = LobbyView.Create(heroSelect.Group.transform.parent, settings, settings.GetComponentInChildren<TMP_Text>(true));
            // Под затемнением и экраном загрузки, как остальные панели.
            lobby.transform.SetSiblingIndex(heroSelect.Group.transform.GetSiblingIndex() + 1);
            SetVisible(lobby.Group, false, instant: true);
            lobby.SwitchTeamButton.onClick.AddListener(() =>
            {
                Click();
                NetworkSession.RequestTeam(NetworkSession.LocalTeam == TeamSide.Dawn ? TeamSide.Dusk : TeamSide.Dawn);
            });
            lobby.ChangeHeroButton.onClick.AddListener(() => Open(heroSelect.Group));
            lobby.StartButton.onClick.AddListener(StartLobbyMatch);
            lobby.LeaveButton.onClick.AddListener(LeaveLobby);
        }

        private void EnterLobby()
        {
            inLobby = true;
            if (loadingText != null) loadingText.alpha = 0f;
            Open(lobby.Group);
            lobby.Refresh();
        }

        private void StartLobbyMatch()
        {
            if (loading || !inLobby || !NetworkSession.IsServer)
                return;
            loading = true;
            Click();
            NetworkSession.BeginMatch();
            StartCoroutine(LoadMatch());
        }

        private void LeaveLobby()
        {
            if (loading || !inLobby)
                return;
            inLobby = false;
            NetworkSession.Shutdown();
            Open(mainGroup);
        }

        private void FailConnect(string message)
        {
            connecting = false;
            loading = false;
            NetworkSession.Shutdown();
            if (current != null) current.interactable = true;
            ShowStatus($"CAN'T JOIN: {message}");
        }

        private void ShowStatus(string text)
        {
            if (loadingText == null)
                return;
            loadingText.alpha = 1f;
            loadingText.SetText(text);
        }

        /// <summary>
        /// Кнопки «Host game», «Join by IP» и поле адреса под главной колонкой. Делаются копией кнопки
        /// «Settings», поэтому выглядят как остальное меню и не требуют пересборки префаба.
        /// </summary>
        private void BuildNetworkControls()
        {
            if (settings == null || addressField != null)
                return;
            Transform column = settings.transform.parent;

            Button host = CloneButton(settings, "HostGame", "HOST GAME", new Vector2(-102f, -335f), new Vector2(196f, 62f), 18f);
            Button join = CloneButton(settings, "JoinByIp", "JOIN BY IP", new Vector2(102f, -335f), new Vector2(196f, 62f), 18f);
            host.onClick.AddListener(OpenHost);
            join.onClick.AddListener(OpenJoin);

            TMP_Text style = settings.GetComponentInChildren<TMP_Text>(true);
            addressField = BuildAddressField(column, settings.GetComponent<Image>(), style,
                new Vector2(0f, -398f), new Vector2(400f, 46f));
            addressField.onSubmit.AddListener(_ => OpenJoin());
        }

        private static Button CloneButton(Button source, string name, string label, Vector2 position, Vector2 size, float fontSize)
        {
            GameObject go = Instantiate(source.gameObject, source.transform.parent);
            go.name = name;
            var rt = (RectTransform)go.transform;
            rt.anchoredPosition = position;
            rt.sizeDelta = size;
            var button = go.GetComponent<Button>();
            button.onClick.RemoveAllListeners();
            TMP_Text text = go.GetComponentInChildren<TMP_Text>(true);
            if (text != null)
            {
                text.rectTransform.sizeDelta = new Vector2(size.x - 16f, size.y - 12f);
                text.enableAutoSizing = false;
                text.fontSize = fontSize;
                text.SetText(label);
            }
            return button;
        }

        private static TMP_InputField BuildAddressField(Transform parent, Image frameStyle, TMP_Text textStyle,
            Vector2 position, Vector2 size)
        {
            // Собираем на выключенном объекте: TMP_InputField должен получить ссылки до OnEnable.
            var go = new GameObject("HostAddress", typeof(RectTransform));
            go.SetActive(false);
            go.layer = parent.gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = position;
            rt.sizeDelta = size;

            var frame = go.AddComponent<Image>();
            if (frameStyle != null)
            {
                frame.sprite = frameStyle.sprite;
                frame.type = frameStyle.type;
            }
            frame.color = new Color(0.62f, 0.62f, 0.7f, 0.95f);

            var area = new GameObject("TextArea", typeof(RectTransform), typeof(RectMask2D));
            area.layer = go.layer;
            var areaRt = (RectTransform)area.transform;
            areaRt.SetParent(rt, false);
            areaRt.anchorMin = Vector2.zero;
            areaRt.anchorMax = Vector2.one;
            areaRt.offsetMin = new Vector2(16f, 6f);
            areaRt.offsetMax = new Vector2(-16f, -6f);

            TextMeshProUGUI text = MakeFieldText(areaRt, "Text", textStyle, new Color(1f, 0.95f, 0.85f, 1f));
            TextMeshProUGUI placeholder = MakeFieldText(areaRt, "Placeholder", textStyle, new Color(0.75f, 0.72f, 0.66f, 0.6f));
            placeholder.SetText("HOST IP, E.G. 192.168.1.20");
            placeholder.fontStyle = FontStyles.Italic;
            placeholder.fontSize = 16f;

            var field = go.AddComponent<TMP_InputField>();
            field.targetGraphic = frame;
            field.textViewport = areaRt;
            field.textComponent = text;
            field.placeholder = placeholder;
            field.lineType = TMP_InputField.LineType.SingleLine;
            field.contentType = TMP_InputField.ContentType.Standard;
            field.characterLimit = 64;
            field.caretColor = new Color(1f, 0.9f, 0.6f, 1f);
            field.customCaretColor = true;
            field.selectionColor = new Color(0.9f, 0.75f, 0.35f, 0.35f);
            Navigation nav = field.navigation;
            nav.mode = Navigation.Mode.None;
            field.navigation = nav;
            field.text = MatchSetup.JoinAddress;

            go.SetActive(true);
            return field;
        }

        private static TextMeshProUGUI MakeFieldText(RectTransform parent, string name, TMP_Text style, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.layer = parent.gameObject.layer;
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            var text = go.AddComponent<TextMeshProUGUI>();
            if (style != null)
            {
                text.font = style.font;
                text.fontSharedMaterial = style.font != null ? style.font.material : style.fontSharedMaterial;
            }
            text.fontSize = 20f;
            text.color = color;
            text.alignment = TextAlignmentOptions.Center;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.raycastTarget = false;
            return text;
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
