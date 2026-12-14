using System.Collections;
using System.Threading.Tasks;
using LastStand.Audio;
using LastStand.Bots;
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
    /// Сетевая игра: «Host game» создаёт комнату Unity Relay (код комнаты, без проброса портов), а если сервисы
    /// Unity недоступны (нет интернета, исчерпан бесплатный лимит) — игру по IP; затем открывает лобби 3×3.
    /// «Join game» — окно ввода кода комнаты или IP хоста, после подключения — то же лобби. В лобби игроки выбирают команду и жмут «Готов», хост начинает
    /// игру → все выбирают героев → когда выбрали все, грузится карта.
    /// Кнопки сети, окно адреса и лобби создаются в коде по образцу кнопок меню (префаб не меняется).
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
        private bool pickPrompted;
        private CanvasGroup joinGroup;
        // Режим одиночной игры на экране выбора героя: 3×3 с ботами или тренировка одним героем.
        private Button soloMode;
        private Button soloDifficulty;

        // Затемнение левой части экрана с золотой кромкой — подложка под кнопки главного экрана.
        // На полноэкранных окнах (выбор героя, лобби, настройки) оно резало бы окно пополам, поэтому живёт вместе с главным экраном.
        private Graphic[] sideDecor;
        private float[] sideDecorAlpha;

        private void Awake()
        {
            CollectSideDecor();
            Time.timeScale = 1f;
            GamePause.Set(false);
            foreach (CanvasGroup g in new[] { heroSelect.Group, settingsView.Group, creditsGroup })
                SetVisible(g, false, instant: true);
            SetVisible(mainGroup, true, instant: true);
            current = mainGroup;
            fade.alpha = 1f;
            fade.blocksRaycasts = true;
            if (loadingText != null) loadingText.alpha = 0f;

            // Сервер ищет героев игроков по имени в этом списке.
            MatchSetup.Roster = heroSelect.Roster;
            BuildNetworkControls();
            BuildLobby();
            BuildSoloModeToggle();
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
            NetworkSession.LobbyChanged -= OnLobbyChanged;
        }

        private void CollectSideDecor()
        {
            var found = new System.Collections.Generic.List<Graphic>();
            foreach (string name in new[] { "Shade", "Edge" })
            {
                Transform child = transform.Find(name);
                Graphic g = child != null ? child.GetComponent<Graphic>() : null;
                if (g != null) found.Add(g);
            }
            sideDecor = found.ToArray();
            sideDecorAlpha = new float[sideDecor.Length];
            for (int i = 0; i < sideDecor.Length; i++)
                sideDecorAlpha[i] = sideDecor[i].color.a;
        }

        /// <summary>Подложка главного экрана появляется и исчезает вместе с ним.</summary>
        private void LateUpdate()
        {
            float visibility = mainGroup.gameObject.activeInHierarchy ? mainGroup.alpha : 0f;
            for (int i = 0; i < sideDecor.Length; i++)
            {
                Graphic g = sideDecor[i];
                Color c = g.color;
                c.a = sideDecorAlpha[i] * visibility;
                g.color = c;
                g.enabled = visibility > 0.001f;
            }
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
                else if (current == lobby.Group) ReadyOrStart();
                else if (current == joinGroup) ConnectToHost();
            }
        }

        private void OnDisable() => GameSettings.Save();

        // ---------- Навигация ----------

        private void Open(CanvasGroup target)
        {
            if (loading || target == current)
                return;
            Click();
            if (target == heroSelect.Group && soloMode != null)
            {
                soloMode.gameObject.SetActive(!inLobby);
                RefreshSoloMode();
            }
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
            foreach (CanvasGroup g in new[] { mainGroup, heroSelect.Group, settingsView.Group, creditsGroup, lobby.Group, joinGroup })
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
            // Сетевая игра: «Lock in» подтверждает героя, карта грузится, когда выберут все.
            if (inLobby)
            {
                Click();
                if (MatchSetup.SelectedHero != null)
                    NetworkSession.LockHero(MatchSetup.SelectedHero.heroName);
                Open(lobby.Group);
                return;
            }
            loading = true;
            Click();
            MatchSetup.Mode = MatchMode.Offline;
            StartCoroutine(LoadMatch());
        }

        // ---------- Сетевая игра ----------

        private void OpenSolo()
        {
            if (loading) return;
            MatchSetup.Mode = MatchMode.Offline;
            Open(heroSelect.Group);
        }

        /// <summary>«Host game»: комната Relay (или игра по IP, если Relay недоступен), хост попадает в лобби.</summary>
        private void OpenHost()
        {
            if (loading) return;
            Click();
            StartCoroutine(HostRoutine());
        }

        private IEnumerator HostRoutine()
        {
            loading = true;
            if (current != null) current.interactable = false;
            NetRelay.Result relay = default;
            if (!NetRelay.Disabled)
            {
                ShowStatus("CREATING ONLINE ROOM...");
                Task<NetRelay.Result> task = NetRelay.CreateAsync(NetworkSession.MaxPlayers - 1);
                while (!task.IsCompleted) yield return null;
                relay = task.Result; // CreateAsync не бросает исключений: ошибка — в Error
            }
            loading = false;
            if (current != null) current.interactable = true;

            HookSession();
            string hostError = null;
            // Relay не получился — та же игра по IP (лобби покажет адрес и что онлайн-комнаты недоступны).
            bool started = relay.Ok && NetworkSession.StartHost(relay, out hostError);
            if (!started)
                started = NetworkSession.StartHost(MatchSetup.DefaultPort, out hostError);
            if (!started)
            {
                ShowStatus(hostError.ToUpperInvariant());
                yield break;
            }
            ShowStatus(string.Empty);
            EnterLobby();
        }

        /// <summary>«Join game»: окно ввода кода комнаты или адреса хоста.</summary>
        private void OpenJoin()
        {
            if (loading) return;
            Open(joinGroup);
            if (addressField != null) addressField.ActivateInputField();
        }

        /// <summary>Окно адреса → «Connect»: подключение, после него — лобби.</summary>
        private void ConnectToHost()
        {
            if (loading || connecting) return;
            string address = addressField != null ? addressField.text : MatchSetup.JoinAddress;
            bool byCode = NetRelay.IsJoinCode(address);
            if (!byCode && !NetworkSession.TryParseAddress(address, out _, out _))
            {
                Click();
                ShowStatus("ENTER THE ROOM CODE OR THE HOST'S IP, E.G. K7P2QX OR 192.168.1.20");
                if (addressField != null) addressField.ActivateInputField();
                return;
            }
            Click();
            MatchSetup.JoinAddress = address.Trim();
            HookSession();
            if (byCode)
            {
                StartCoroutine(JoinByCode(MatchSetup.JoinAddress.ToUpperInvariant()));
                return;
            }
            if (!NetworkSession.StartClient(MatchSetup.JoinAddress, string.Empty, string.Empty, out string joinError))
            {
                ShowStatus(joinError.ToUpperInvariant());
                return;
            }
            loading = true;
            connecting = true;
            connectDeadline = Time.unscaledTime + ConnectTimeout;
            current.interactable = false;
            ShowStatus($"CONNECTING TO {MatchSetup.JoinAddress}...  (ESC — CANCEL)");
        }

        /// <summary>Вход по коду комнаты: найти комнату Relay, затем подключиться как обычно.</summary>
        private IEnumerator JoinByCode(string code)
        {
            loading = true;
            current.interactable = false;
            ShowStatus($"LOOKING FOR ROOM {code}...");
            Task<NetRelay.Result> task = NetRelay.JoinAsync(code);
            while (!task.IsCompleted) yield return null;
            NetRelay.Result relay = task.Result;
            if (!relay.Ok || !NetworkSession.StartClient(relay, string.Empty, string.Empty, out string joinError))
            {
                loading = false;
                current.interactable = true;
                string reason = relay.Ok ? "CAN'T CONNECT" : relay.Error.ToUpperInvariant();
                ShowStatus($"CAN'T JOIN ROOM {code}: {reason}. YOU CAN ALSO JOIN BY THE HOST'S IP");
                yield break;
            }
            connecting = true;
            connectDeadline = Time.unscaledTime + ConnectTimeout;
            ShowStatus($"CONNECTING TO ROOM {code}...  (ESC — CANCEL)");
        }

        private void HookSession()
        {
            NetworkSession.Connected -= OnNetConnected;
            NetworkSession.Disconnected -= OnNetDisconnected;
            NetworkSession.LobbyChanged -= OnLobbyChanged;
            NetworkSession.Connected += OnNetConnected;
            NetworkSession.Disconnected += OnNetDisconnected;
            NetworkSession.LobbyChanged += OnLobbyChanged;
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

        /// <summary>
        /// Этап сетевой игры сменился: начался выбор героев — открываем выбор (один раз, дальше — кнопка «Pick hero»);
        /// герой выбран и матч начался (или уже шёл, когда мы подключились) — грузим карту.
        /// </summary>
        private void OnLobbyChanged()
        {
            if (!inLobby || loading || !NetworkSession.TryGetLocalEntry(out NetProtocol.LobbyEntry me))
                return;
            NetProtocol.LobbyPhase phase = NetworkSession.Phase;
            if (phase == NetProtocol.LobbyPhase.Lobby)
            {
                pickPrompted = false;
                return;
            }
            if (!me.Locked)
            {
                if (!pickPrompted && current != heroSelect.Group)
                {
                    pickPrompted = true;
                    Open(heroSelect.Group);
                }
                return;
            }
            if (phase == NetProtocol.LobbyPhase.Started)
            {
                loading = true;
                if (loadingText != null) loadingText.alpha = 0f;
                StartCoroutine(LoadMatch());
            }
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
            lobby.StartButton.onClick.AddListener(ReadyOrStart);
            lobby.LeaveButton.onClick.AddListener(LeaveLobby);
            lobby.BotsButton.onClick.AddListener(() =>
            {
                Click();
                NetworkSession.SetFillWithBots(!NetworkSession.FillWithBots);
            });
            lobby.DifficultyButton.onClick.AddListener(() =>
            {
                Click();
                NetworkSession.SetBotDifficulty(BotTuning.Next(NetworkSession.BotDifficulty));
            });
        }

        private void EnterLobby()
        {
            inLobby = true;
            pickPrompted = false;
            if (loadingText != null) loadingText.alpha = 0f;
            Open(lobby.Group);
            lobby.Refresh();
            // Подключились к игре, где уже выбирают героев или идёт матч.
            OnLobbyChanged();
        }

        /// <summary>Кнопка лобби: у хоста — «Начать игру» (когда все готовы), у остальных — «Готов» / «Не готов».</summary>
        private void ReadyOrStart()
        {
            if (loading || !inLobby || NetworkSession.Phase != NetProtocol.LobbyPhase.Lobby)
                return;
            Click();
            if (NetworkSession.IsServer)
            {
                if (!NetworkSession.BeginPicking())
                    lobby.ShowStatus("NOT EVERYONE IS READY YET");
            }
            else if (NetworkSession.TryGetLocalEntry(out NetProtocol.LobbyEntry me))
                NetworkSession.RequestReady(!me.Ready);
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
        /// Кнопки «Host game», «Join game» и поле адреса под главной колонкой. Делаются копией кнопки
        /// «Settings», поэтому выглядят как остальное меню и не требуют пересборки префаба.
        /// </summary>
        /// <summary>Кнопка режима одиночной игры над «Back» и «Lock in» (в сетевом лобби скрыта).</summary>
        private void BuildSoloModeToggle()
        {
            Button back = heroSelect.BackButton;
            if (back == null || soloMode != null)
                return;
            soloMode = CloneButton(back, "SoloMode", string.Empty, new Vector2(-140f, -345f), new Vector2(440f, 50f), 19f);
            soloMode.onClick.AddListener(() =>
            {
                Click();
                MatchSetup.SoloWithBots = !MatchSetup.SoloWithBots;
                RefreshSoloMode();
            });
            soloDifficulty = CloneButton(back, "BotDifficulty", string.Empty, new Vector2(225f, -345f), new Vector2(270f, 50f), 19f);
            soloDifficulty.onClick.AddListener(() =>
            {
                Click();
                MatchSetup.BotDifficulty = BotTuning.Next(MatchSetup.BotDifficulty);
                RefreshSoloMode();
            });
            RefreshSoloMode();
        }

        private void RefreshSoloMode()
        {
            TMP_Text text = soloMode != null ? soloMode.GetComponentInChildren<TMP_Text>(true) : null;
            if (text != null)
                text.SetText(MatchSetup.SoloWithBots ? "MODE: 3 VS 3 WITH BOTS" : "MODE: SOLO PRACTICE");
            if (soloDifficulty == null)
                return;
            // Сложность нужна только в матче с ботами (и не в сетевом лобби — там её выбирает хост).
            soloDifficulty.gameObject.SetActive(soloMode.gameObject.activeSelf && MatchSetup.SoloWithBots);
            TMP_Text label = soloDifficulty.GetComponentInChildren<TMP_Text>(true);
            if (label != null)
                label.SetText($"BOTS: {BotTuning.Label(MatchSetup.BotDifficulty)}");
        }

        private void BuildNetworkControls()
        {
            if (settings == null || addressField != null)
                return;

            Button host = CloneButton(settings, "HostGame", "HOST GAME", new Vector2(-102f, -335f), new Vector2(196f, 62f), 18f);
            Button join = CloneButton(settings, "JoinByIp", "JOIN GAME", new Vector2(102f, -335f), new Vector2(196f, 62f), 18f);
            host.onClick.AddListener(OpenHost);
            join.onClick.AddListener(OpenJoin);
            BuildJoinDialog();
        }

        /// <summary>Окно «Join game»: поле кода комнаты или адреса хоста, «Connect» и «Back». Как остальные панели — во весь экран.</summary>
        private void BuildJoinDialog()
        {
            Transform parent = heroSelect.Group.transform.parent;
            var root = new GameObject("JoinByIpDialog", typeof(RectTransform), typeof(CanvasGroup));
            root.layer = parent.gameObject.layer;
            var rt = (RectTransform)root.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            rt.SetSiblingIndex(heroSelect.Group.transform.GetSiblingIndex() + 1);
            joinGroup = root.GetComponent<CanvasGroup>();

            TMP_Text style = settings.GetComponentInChildren<TMP_Text>(true);
            Image frameStyle = settings.GetComponent<Image>();
            LobbyView.MakeImage(rt, "Dialog", Vector2.zero, new Vector2(620f, 320f), new Color(0.04f, 0.05f, 0.08f, 0.92f), frameStyle);
            LobbyView.MakeText(rt, "Title", style, "JOIN GAME", new Vector2(0f, 105f), new Vector2(560f, 54f), 36f,
                new Color(0.988f, 0.898f, 0.69f));
            LobbyView.MakeText(rt, "Hint", style, "ENTER THE ROOM CODE (OR IP) SHOWN IN THE HOST'S LOBBY", new Vector2(0f, 60f),
                new Vector2(580f, 30f), 15f, new Color(0.66f, 0.71f, 0.78f, 0.8f));
            addressField = BuildAddressField(rt, frameStyle, style, new Vector2(0f, 5f), new Vector2(440f, 50f));
            addressField.onSubmit.AddListener(_ => ConnectToHost());

            Button connect = LobbyView.CloneButton(settings, rt, "Connect", "CONNECT", new Vector2(-115f, -90f), new Vector2(210f, 60f));
            Button back = LobbyView.CloneButton(settings, rt, "Back", "BACK", new Vector2(115f, -90f), new Vector2(210f, 60f));
            connect.onClick.AddListener(ConnectToHost);
            back.onClick.AddListener(() => Open(mainGroup));
            SetVisible(joinGroup, false, instant: true);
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
            placeholder.SetText("ROOM CODE OR IP, E.G. K7P2QX");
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
