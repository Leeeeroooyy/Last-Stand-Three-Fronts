using System;
using System.Collections.Generic;
using System.Net;
using LastStand.Core;
using LastStand.Map;
using LastStand.Match;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
using Unity.Networking.Transport.Relay;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace LastStand.Net
{
    /// <summary>
    /// Сетевая сессия: создаёт NetworkManager (Netcode for GameObjects) и Unity Transport в коде,
    /// запускает хост или клиента, принимает подключения и раздаёт входящие сообщения.
    /// Живёт между сценами (меню → карта) и закрывается при выходе в меню.
    /// Сцену карты каждый участник грузит сам: встроенное управление сценами Netcode выключено.
    /// </summary>
    [DefaultExecutionOrder(-900)]
    public sealed class NetworkSession : MonoBehaviour
    {
        /// <summary>Номер игрока-хоста (и игрока одиночной игры).</summary>
        public const int HostPlayerId = 1;
        /// <summary>Сколько всего людей в матче (3×3).</summary>
        public const int MaxPlayers = 6;

        /// <summary>Что сервер знает о подключившемся клиенте.</summary>
        public sealed class ClientInfo
        {
            public ulong ClientId;
            /// <summary>Номер игрока в матче: не меняется, когда игрок переподключается (а номер подключения — новый).</summary>
            public int PlayerId;
            /// <summary>Постоянный ключ игрока (из запроса на подключение): по нему вернувшийся получает своего героя.</summary>
            public string ReconnectKey;
            public string HeroName;
            public string PlayerName;
            /// <summary>Команда, выбранная в лобби.</summary>
            public TeamSide Team;
            /// <summary>Нажал «Готов» в лобби.</summary>
            public bool Ready;
            /// <summary>Подтвердил героя на этапе выбора.</summary>
            public bool Locked;
        }

        private NetworkManager manager;
        private UnityTransport transport;
        private bool messagesRegistered;
        private bool shuttingDown;
        private readonly Dictionary<ulong, ClientInfo> clients = new Dictionary<ulong, ClientInfo>();
        private readonly HashSet<ulong> readyClients = new HashSet<ulong>();
        /// <summary>Сервер: игроки, которые вышли из идущего матча (по ключу) — их герой ждёт их на карте.</summary>
        private readonly Dictionary<string, ClientInfo> departed = new Dictionary<string, ClientInfo>();
        private int nextPlayerId = HostPlayerId + 1;
        private static NetProtocol.LobbyPhase phase;
        private static bool fillWithBots;
        private const string FillWithBotsKey = "ls.net_bots";
        private static LastStand.Bots.BotDifficulty botDifficulty = LastStand.Bots.BotDifficulty.Normal;

        // Лобби: у сервера — собирается из clients, у клиента — последнее сообщение сервера.
        private static readonly List<NetProtocol.LobbyEntry> lobby = new List<NetProtocol.LobbyEntry>(MaxPlayers);

        /// <summary>Сколько игроков может быть в одной команде (3×3).</summary>
        public const int TeamSize = MaxPlayers / 2;

        /// <summary>Игроки лобби (номер игрока, команда, имя, герой), по номеру игрока.</summary>
        public static IReadOnlyList<NetProtocol.LobbyEntry> LobbyEntries => lobby;

        /// <summary>
        /// Пустые места займут боты (хост включает в лобби, все видят). Боты уступают место людям,
        /// которые входят в идущий матч, и подхватывают героя игрока, который вышел, пока он не вернётся.
        /// </summary>
        public static bool FillWithBots => Instance != null && fillWithBots;

        /// <summary>Хост: включить или выключить ботов на пустые места (до начала матча). Выбор запоминается.</summary>
        public static void SetFillWithBots(bool on)
        {
            NetworkSession session = Instance;
            if (session == null || session.manager == null || !session.manager.IsServer
                || phase == NetProtocol.LobbyPhase.Started || fillWithBots == on)
                return;
            fillWithBots = on;
            PlayerPrefs.SetInt(FillWithBotsKey, on ? 1 : 0);
            PlayerPrefs.Save();
            session.BroadcastLobby();
        }

        /// <summary>Сложность ботов сетевой игры (выбирает хост в лобби, все видят).</summary>
        public static LastStand.Bots.BotDifficulty BotDifficulty => Instance != null ? botDifficulty : LastStand.Bots.BotDifficulty.Normal;

        /// <summary>Хост: сменить сложность ботов (до начала матча). Выбор общий с одиночной игрой.</summary>
        public static void SetBotDifficulty(LastStand.Bots.BotDifficulty difficulty)
        {
            NetworkSession session = Instance;
            if (session == null || session.manager == null || !session.manager.IsServer
                || phase == NetProtocol.LobbyPhase.Started || botDifficulty == difficulty)
                return;
            botDifficulty = difficulty;
            MatchSetup.BotDifficulty = difficulty;
            session.BroadcastLobby();
        }

        /// <summary>Сервер: сколько людей в команде (включая вышедших из идущего матча — их места держатся за ними).</summary>
        public static int CountTeamPlayers(TeamSide team) => Instance != null ? Instance.CountTeam(team) : 0;

        /// <summary>Этап: сбор игроков, выбор героев или матч идёт.</summary>
        public static NetProtocol.LobbyPhase Phase => Instance != null ? phase : NetProtocol.LobbyPhase.Lobby;

        /// <summary>Герои выбраны, матч идёт (новые игроки выбирают героя и сразу входят в матч).</summary>
        public static bool MatchStarted => Phase == NetProtocol.LobbyPhase.Started;

        /// <summary>Запись лобби игрока за этим компьютером (false — его ещё нет в лобби).</summary>
        public static bool TryGetLocalEntry(out NetProtocol.LobbyEntry entry)
        {
            int id = LocalPlayerId;
            foreach (NetProtocol.LobbyEntry e in lobby)
                if (id != 0 && e.PlayerId == id) { entry = e; return true; }
            entry = default;
            return false;
        }

        /// <summary>
        /// Номер игрока за этим компьютером (хост — 1; клиент — когда сервер пришлёт лобби: номер игрока
        /// назначает сервер, при переподключении он прежний).
        /// </summary>
        public static int LocalPlayerId
        {
            get
            {
                if (Instance == null || Instance.manager == null)
                    return 0;
                if (Instance.manager.IsServer)
                    return HostPlayerId;
                if (!Instance.manager.IsConnectedClient)
                    return 0;
                ulong me = Instance.manager.LocalClientId;
                foreach (NetProtocol.LobbyEntry e in lobby)
                    if (e.ClientId == me) return e.PlayerId;
                return 0;
            }
        }

        /// <summary>Постоянный ключ этого компьютера для переподключения (можно задать аргументом -netkey).</summary>
        public static string LocalReconnectKey
        {
            get
            {
                string[] args = Environment.GetCommandLineArgs();
                for (int i = 0; i + 1 < args.Length; i++)
                    if (args[i] == "-netkey" && !string.IsNullOrWhiteSpace(args[i + 1]))
                        return args[i + 1].Trim();
                const string prefsKey = "ls.net_key";
                string key = PlayerPrefs.GetString(prefsKey, string.Empty);
                if (string.IsNullOrEmpty(key))
                {
                    key = Guid.NewGuid().ToString("N");
                    PlayerPrefs.SetString(prefsKey, key);
                    PlayerPrefs.Save();
                }
                return key;
            }
        }

        /// <summary>Команда игрока за этим компьютером по данным лобби (Neutral — ещё неизвестна).</summary>
        public static TeamSide LocalTeam
        {
            get
            {
                int id = LocalPlayerId;
                foreach (NetProtocol.LobbyEntry e in lobby)
                    if (e.PlayerId == id) return e.Team;
                return TeamSide.Neutral;
            }
        }

        public static NetworkSession Instance { get; private set; }

        /// <summary>Идёт сетевая игра (хост запущен или клиент подключается/подключён).</summary>
        public static bool IsActive => Instance != null && Instance.manager != null && Instance.manager.IsListening;
        /// <summary>Этот компьютер ведёт матч (хост).</summary>
        public static bool IsServer => IsActive && Instance.manager.IsServer;
        /// <summary>Этот компьютер — только клиент: показывает мир, приказы отправляет на сервер.</summary>
        public static bool IsClientOnly => IsActive && !Instance.manager.IsServer;

        /// <summary>Причина последнего отключения (для меню).</summary>
        public static string LastDisconnectReason { get; private set; }

        /// <summary>Забрать причину отключения, чтобы показать её один раз (меню после возврата).</summary>
        public static string TakeDisconnectReason()
        {
            string reason = LastDisconnectReason;
            LastDisconnectReason = null;
            return reason;
        }

        public NetworkManager Manager => manager;
        public ulong LocalClientId => manager != null ? manager.LocalClientId : 0;

        /// <summary>Сервер: номер игрока по номеру подключения (хост — 1, клиенты — 2, 3…; 0 — неизвестен).</summary>
        public static int PlayerIdOf(ulong clientId)
        {
            if (clientId == NetworkManager.ServerClientId)
                return HostPlayerId;
            if (Instance != null && Instance.clients.TryGetValue(clientId, out ClientInfo info))
                return info.PlayerId;
            return 0;
        }

        /// <summary>Сервер: номер подключения игрока. false — игрок сейчас не подключён.</summary>
        public static bool TryGetClientId(int playerId, out ulong clientId)
        {
            clientId = 0;
            if (Instance == null)
                return false;
            foreach (ClientInfo c in Instance.clients.Values)
                if (c.PlayerId == playerId) { clientId = c.ClientId; return true; }
            return false;
        }

        // ---------- События ----------

        /// <summary>Клиент: сервер принял подключение.</summary>
        public static event Action Connected;
        /// <summary>Клиент: связь с сервером потеряна или подключение отклонено (причина).</summary>
        public static event Action<string> Disconnected;
        /// <summary>Сервер: клиент загрузил карту и готов (номер подключения).</summary>
        public static event Action<ulong> ClientReady;
        /// <summary>Сервер: клиент отключился.</summary>
        public static event Action<ulong> ClientLeft;
        /// <summary>Сервер: пришёл приказ от клиента.</summary>
        public static event Action<ulong, PlayerCommand> CommandReceived;
        /// <summary>Клиент: сервер прислал героя.</summary>
        public static event Action<NetProtocol.HeroSpawn> SpawnReceived;
        /// <summary>Клиент: часть снимка мира (время сервера, время матча, состояния юнитов).</summary>
        public static event Action<float, float, List<NetProtocol.UnitState>> SnapshotReceived;
        /// <summary>Клиент: пачка событий боя.</summary>
        public static event Action<List<NetProtocol.GameEvent>> EventsReceived;
        /// <summary>Клиент: состояние героев (уровни, предметы, золото своего героя).</summary>
        public static event Action<List<NetProtocol.HeroState>> HeroStatesReceived;
        /// <summary>Клиент: сервер отклонил приказ.</summary>
        public static event Action<string> ErrorReceived;
        /// <summary>Хост и клиенты: изменился состав лобби или этап.</summary>
        public static event Action LobbyChanged;

        private static readonly List<NetProtocol.UnitState> snapshotBuffer = new List<NetProtocol.UnitState>(NetProtocol.SnapshotUnitsPerMessage);
        private static readonly List<NetProtocol.GameEvent> eventBuffer = new List<NetProtocol.GameEvent>(64);
        private static readonly List<NetProtocol.HeroState> heroStateBuffer = new List<NetProtocol.HeroState>(MaxPlayers);

        private static readonly string[] MessageNames =
        {
            NetProtocol.Ready, NetProtocol.Command, NetProtocol.Spawn, NetProtocol.Snapshot,
            NetProtocol.Events, NetProtocol.HeroStates, NetProtocol.Error, NetProtocol.Lobby, NetProtocol.LobbyRequest
        };

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
            LastDisconnectReason = null;
            Connected = null;
            Disconnected = null;
            ClientReady = null;
            ClientLeft = null;
            CommandReceived = null;
            SpawnReceived = null;
            SnapshotReceived = null;
            EventsReceived = null;
            HeroStatesReceived = null;
            ErrorReceived = null;
            LobbyChanged = null;
            lobby.Clear();
            phase = NetProtocol.LobbyPhase.Lobby;
            fillWithBots = false;
        }

        // ================= Запуск =================

        /// <summary>Код комнаты Relay (у хоста и у вошедшего по коду); null — игра по IP.</summary>
        public static string JoinCode { get; private set; }

        /// <summary>Создать игру: этот компьютер — сервер и игрок. Слушает порт на всех сетевых адресах.</summary>
        public static bool StartHost(ushort port, out string error) => StartHostCore(port, null, out error);

        /// <summary>Создать игру через Unity Relay: друзья входят по коду комнаты, порт открывать не нужно.</summary>
        public static bool StartHost(in NetRelay.Result relay, out string error) =>
            StartHostCore(MatchSetup.DefaultPort, relay, out error);

        private static bool StartHostCore(ushort port, NetRelay.Result? relay, out string error)
        {
            Shutdown();
            NetworkSession session = Create();
            if (relay.HasValue)
                session.transport.SetRelayServerData(relay.Value.Data);
            else
                session.transport.SetConnectionData("127.0.0.1", port, ListenAddress());
            session.manager.NetworkConfig.ConnectionData = Array.Empty<byte>();
            if (!session.manager.StartHost())
            {
                error = $"Can't host on port {port}";
                session.Close();
                return false;
            }
            session.RegisterMessages();
            session.clients[NetworkManager.ServerClientId] = new ClientInfo
            {
                ClientId = NetworkManager.ServerClientId,
                PlayerId = HostPlayerId,
                HeroName = string.Empty,
                PlayerName = "Host",
                Team = TeamSide.Dawn,
                Ready = true
            };
            phase = NetProtocol.LobbyPhase.Lobby;
            fillWithBots = PlayerPrefs.GetInt(FillWithBotsKey, 1) != 0;
            botDifficulty = MatchSetup.BotDifficulty;
            JoinCode = relay.HasValue ? relay.Value.JoinCode : null;
            session.BroadcastLobby();
            GamePause.FreezesTime = false;
            MatchSetup.Mode = MatchMode.Host;
            error = null;
            Debug.Log(relay.HasValue ? $"[Net] Хост запущен через Relay, код комнаты {JoinCode}." : $"[Net] Хост запущен, порт {port}.");
            return true;
        }

        /// <summary>
        /// Подключиться к хосту. Результат придёт событием Connected или Disconnected.
        /// address — IPv4 (можно «ip:порт» или localhost).
        /// </summary>
        public static bool StartClient(string address, string heroName, string playerName, out string error)
        {
            Shutdown();
            if (!TryParseAddress(address, out string ip, out ushort port))
            {
                error = "Invalid IP address";
                return false;
            }
            return StartClientCore(t => t.SetConnectionData(ip, port), $"{ip}:{port}", null, heroName, playerName, out error);
        }

        /// <summary>Войти в комнату Relay (данные — из NetRelay.JoinAsync).</summary>
        public static bool StartClient(in NetRelay.Result relay, string heroName, string playerName, out string error)
        {
            Shutdown();
            RelayServerData data = relay.Data;
            return StartClientCore(t => t.SetRelayServerData(data), $"room {relay.JoinCode}", relay.JoinCode,
                heroName, playerName, out error);
        }

        private static bool StartClientCore(Action<UnityTransport> configure, string target, string joinCode,
            string heroName, string playerName, out string error)
        {
            NetworkSession session = Create();
            configure(session.transport);
            session.manager.NetworkConfig.ConnectionData = NetProtocol.WriteJoinRequest(new NetProtocol.JoinRequest
            {
                Version = NetProtocol.Version, HeroName = heroName, PlayerName = playerName,
                ReconnectKey = LocalReconnectKey
            });
            if (!session.manager.StartClient())
            {
                error = $"Can't connect to {target}";
                session.Close();
                return false;
            }
            session.RegisterMessages();
            JoinCode = joinCode;
            GamePause.FreezesTime = false;
            MatchSetup.Mode = MatchMode.Client;
            LastDisconnectReason = null;
            error = null;
            Debug.Log($"[Net] Подключение к {target}…");
            return true;
        }

        /// <summary>Где хост слушает: все адреса компьютера, или -netlisten адрес (например 127.0.0.1 — только этот компьютер).</summary>
        private static string ListenAddress()
        {
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i + 1 < args.Length; i++)
                if (args[i] == "-netlisten" && IPAddress.TryParse(args[i + 1], out _))
                    return args[i + 1];
            return "0.0.0.0";
        }

        /// <summary>Закрыть сессию (выход в меню, ошибка). Можно вызывать, когда сессии нет.</summary>
        public static void Shutdown()
        {
            if (Instance != null)
                Instance.Close();
        }

        /// <summary>Разбор «ip», «ip:порт», «localhost». Порт по умолчанию — MatchSetup.DefaultPort.</summary>
        public static bool TryParseAddress(string text, out string ip, out ushort port)
        {
            ip = null;
            port = MatchSetup.DefaultPort;
            if (string.IsNullOrWhiteSpace(text))
                return false;
            text = text.Trim();
            int colon = text.LastIndexOf(':');
            if (colon > 0)
            {
                if (!ushort.TryParse(text.Substring(colon + 1), out port) || port == 0)
                    return false;
                text = text.Substring(0, colon);
            }
            if (string.Equals(text, "localhost", StringComparison.OrdinalIgnoreCase))
                text = "127.0.0.1";
            if (!IPAddress.TryParse(text, out IPAddress parsed) ||
                parsed.AddressFamily != System.Net.Sockets.AddressFamily.InterNetwork)
                return false;
            ip = parsed.ToString();
            return true;
        }

        private static NetworkSession Create()
        {
            // Компоненты добавляются на выключенный объект: NetworkManager должен получить настройки до Awake.
            var go = new GameObject("NetworkSession");
            go.SetActive(false);
            var transport = go.AddComponent<UnityTransport>();
            var manager = go.AddComponent<NetworkManager>();
            manager.NetworkConfig = new NetworkConfig
            {
                NetworkTransport = transport,
                ConnectionApproval = true,
                EnableSceneManagement = false,
                TickRate = 30,
                ClientConnectionBufferTimeout = 10
            };
            var session = go.AddComponent<NetworkSession>();
            session.manager = manager;
            session.transport = transport;
            Instance = session;
            go.SetActive(true);
            DontDestroyOnLoad(go);
            // Прошлая сессия могла ещё не уничтожиться (Destroy срабатывает в конце кадра).
            if (NetworkManager.Singleton != manager)
                manager.SetSingleton();

            manager.ConnectionApprovalCallback = session.Approve;
            manager.OnClientConnectedCallback += session.OnClientConnected;
            manager.OnClientDisconnectCallback += session.OnClientDisconnected;
            manager.OnTransportFailure += session.OnTransportFailure;
            return session;
        }

        private void Close()
        {
            if (shuttingDown)
                return;
            shuttingDown = true;
            if (manager != null)
            {
                manager.OnClientConnectedCallback -= OnClientConnected;
                manager.OnClientDisconnectCallback -= OnClientDisconnected;
                manager.OnTransportFailure -= OnTransportFailure;
                if (messagesRegistered && manager.CustomMessagingManager != null)
                {
                    foreach (string name in MessageNames)
                        manager.CustomMessagingManager.UnregisterNamedMessageHandler(name);
                }
                if (!manager.ShutdownInProgress)
                    manager.Shutdown();
            }
            messagesRegistered = false;
            clients.Clear();
            readyClients.Clear();
            departed.Clear();
            JoinCode = null;
            lobby.Clear();
            phase = NetProtocol.LobbyPhase.Lobby;
            fillWithBots = false;
            PlayerCommands.Channel = null; // снова локальный канал
            GamePause.FreezesTime = true;
            MatchSetup.Mode = MatchMode.Offline;
            if (Instance == this)
                Instance = null;
            closedAt = Time.unscaledTime;
            Debug.Log("[Net] Сессия закрыта.");
        }

        private float closedAt;

        /// <summary>
        /// Закрытая сессия удаляется, когда Netcode закончил выключение. Если удалить объект сразу после
        /// Shutdown(), NetworkManager при уничтожении выключается ещё раз и обращается к уже удалённому
        /// транспорту — игра у клиента падала при выходе из матча.
        /// </summary>
        private void Update()
        {
            if (shuttingDown && (manager == null || !manager.ShutdownInProgress || Time.unscaledTime - closedAt > 3f))
                Destroy(gameObject);
        }

        private void OnEnable() => SceneManager.activeSceneChanged += OnActiveSceneChanged;
        private void OnDisable() => SceneManager.activeSceneChanged -= OnActiveSceneChanged;

        private void OnActiveSceneChanged(Scene from, Scene to)
        {
            // Вернулись в меню любым путём — сетевая игра закончилась.
            if (to.name == SceneNames.MainMenu)
                Close();
        }

        // ================= Подключения (сервер) =================

        private void Approve(NetworkManager.ConnectionApprovalRequest request, NetworkManager.ConnectionApprovalResponse response)
        {
            response.CreatePlayerObject = false;
            response.Pending = false;

            // Хост подключается сам к себе.
            if (request.ClientNetworkId == NetworkManager.ServerClientId)
            {
                response.Approved = true;
                return;
            }

            if (!NetProtocol.TryReadJoinRequest(request.Payload, out NetProtocol.JoinRequest join))
            {
                Refuse(response, "Bad join request");
                return;
            }
            if (join.Version != NetProtocol.Version)
            {
                Refuse(response, $"Game version mismatch (host {NetProtocol.Version}, you {join.Version})");
                return;
            }
            string key = string.IsNullOrWhiteSpace(join.ReconnectKey) ? null : join.ReconnectKey.Trim();
            if (key != null && key.Length > 64) key = key.Substring(0, 64);

            // Игра вылетела, а сервер ещё не заметил обрыв: старое подключение с этим ключом закрываем.
            if (key != null && phase == NetProtocol.LobbyPhase.Started)
            {
                ulong stale = ulong.MaxValue;
                foreach (ClientInfo c in clients.Values)
                    if (c.ReconnectKey == key && readyClients.Contains(c.ClientId)) { stale = c.ClientId; break; }
                if (stale != ulong.MaxValue)
                {
                    Debug.Log($"[Net] Клиент {stale} переподключается — старое подключение закрыто.");
                    ForgetClient(stale);
                    manager.DisconnectClient(stale, "You connected again from another game");
                }
            }

            // Вернулся игрок, вышедший из идущего матча: тот же номер, команда и герой.
            if (key != null && phase == NetProtocol.LobbyPhase.Started && departed.TryGetValue(key, out ClientInfo back))
            {
                departed.Remove(key);
                back.ClientId = request.ClientNetworkId;
                back.Ready = true;
                back.Locked = true;
                clients[request.ClientNetworkId] = back;
                response.Approved = true;
                Debug.Log($"[Net] Игрок {back.PlayerId} ({back.PlayerName}) переподключился (клиент {request.ClientNetworkId}).");
                return;
            }

            // Хост тоже в clients (номер подключения 0). Места вышедших из матча держатся за ними.
            TeamSide team = PickLobbyTeam();
            if (clients.Count + departed.Count >= MaxPlayers || team == TeamSide.Neutral)
            {
                Refuse(response, "The game is full");
                return;
            }
            if (phase == NetProtocol.LobbyPhase.Picking)
            {
                Refuse(response, "Players are picking heroes, try again in a minute");
                return;
            }

            // Ключ занят подключённым игроком (две копии игры на одном компьютере) — без переподключения.
            if (key != null)
                foreach (ClientInfo c in clients.Values)
                    if (c.ReconnectKey == key) { key = null; break; }

            int playerId = nextPlayerId++;
            string name = string.IsNullOrWhiteSpace(join.PlayerName) ? $"Player {playerId}" : join.PlayerName.Trim();
            if (name.Length > 24) name = name.Substring(0, 24);
            clients[request.ClientNetworkId] = new ClientInfo
            {
                ClientId = request.ClientNetworkId, PlayerId = playerId, ReconnectKey = key,
                HeroName = string.Empty, PlayerName = name, Team = team
            };
            response.Approved = true;
            Debug.Log($"[Net] Принят клиент {request.ClientNetworkId}: {name}, команда {team}.");
        }

        private static void Refuse(NetworkManager.ConnectionApprovalResponse response, string reason)
        {
            response.Approved = false;
            response.Reason = reason;
            Debug.Log($"[Net] Подключение отклонено: {reason}");
        }

        public bool TryGetClient(ulong clientId, out ClientInfo info) => clients.TryGetValue(clientId, out info);

        /// <summary>Сервер: клиенты, которые загрузили карту и получают мир.</summary>
        public IReadOnlyCollection<ulong> ReadyClients => readyClients;

        private void OnClientConnected(ulong clientId)
        {
            if (manager.IsServer)
            {
                if (clientId != NetworkManager.ServerClientId)
                    BroadcastLobby();
                return;
            }
            if (clientId == manager.LocalClientId)
            {
                Debug.Log($"[Net] Подключено, номер клиента {clientId}.");
                Connected?.Invoke();
            }
        }

        private void OnClientDisconnected(ulong clientId)
        {
            if (manager == null)
                return;
            if (manager.IsServer)
            {
                if (clientId != NetworkManager.ServerClientId)
                    ForgetClient(clientId);
                return;
            }

            // Клиент: отключили нас (или не приняли).
            LastDisconnectReason = FriendlyReason(manager.DisconnectReason);
            Debug.LogWarning($"[Net] Отключено от сервера: {LastDisconnectReason}");
            Action<string> handler = Disconnected;
            Close();
            handler?.Invoke(LastDisconnectReason);
        }

        /// <summary>Сервер: клиент ушёл. Повторный вызов для того же клиента ничего не делает.</summary>
        private void ForgetClient(ulong clientId)
        {
            if (!clients.TryGetValue(clientId, out ClientInfo left))
                return;
            // ClientLeft — пока клиент ещё в списке (по нему находится номер игрока).
            bool wasInMatch = readyClients.Contains(clientId);
            Debug.Log($"[Net] Клиент {clientId} отключился.");
            ClientLeft?.Invoke(clientId);
            if (wasInMatch && phase == NetProtocol.LobbyPhase.Started && !string.IsNullOrEmpty(left.ReconnectKey))
                departed[left.ReconnectKey] = left; // герой ждёт на карте
            clients.Remove(clientId);
            readyClients.Remove(clientId);
            // Ушёл тот, кого ждали на выборе героев, — возможно, все остальные уже выбрали.
            if (!TryFinishPicking())
                BroadcastLobby();
        }

        /// <summary>Служебный текст Netcode («[Disconnect Event]…») — в понятную причину.</summary>
        private static string FriendlyReason(string reason)
        {
            if (string.IsNullOrEmpty(reason))
                return "Connection lost";
            if (reason.StartsWith("[Disconnect Event]", StringComparison.Ordinal))
                return reason.Contains("ClosedByRemote") ? "The host closed the game" : "Connection lost";
            return reason;
        }

        private void OnTransportFailure()
        {
            LastDisconnectReason = "Network error";
            Debug.LogError("[Net] Ошибка сетевого транспорта.");
            bool wasClient = manager != null && !manager.IsServer;
            Action<string> handler = Disconnected;
            Close();
            if (wasClient)
                handler?.Invoke(LastDisconnectReason);
        }

        // ================= Сообщения =================

        private void RegisterMessages()
        {
            CustomMessagingManager m = manager.CustomMessagingManager;
            m.RegisterNamedMessageHandler(NetProtocol.Ready, OnReadyMessage);
            m.RegisterNamedMessageHandler(NetProtocol.Command, OnCommandMessage);
            m.RegisterNamedMessageHandler(NetProtocol.Spawn, OnSpawnMessage);
            m.RegisterNamedMessageHandler(NetProtocol.Snapshot, OnSnapshotMessage);
            m.RegisterNamedMessageHandler(NetProtocol.Events, OnEventsMessage);
            m.RegisterNamedMessageHandler(NetProtocol.HeroStates, OnHeroStatesMessage);
            m.RegisterNamedMessageHandler(NetProtocol.Lobby, OnLobbyMessage);
            m.RegisterNamedMessageHandler(NetProtocol.LobbyRequest, OnLobbyRequestMessage);
            m.RegisterNamedMessageHandler(NetProtocol.Error, OnErrorMessage);
            messagesRegistered = true;
        }

        private void OnReadyMessage(ulong sender, FastBufferReader reader)
        {
            if (!manager.IsServer || sender == NetworkManager.ServerClientId || !clients.ContainsKey(sender))
                return;
            // Запоминаем: если карта у хоста ещё грузится, NetMatchSync заберёт клиента при старте.
            readyClients.Add(sender);
            ClientReady?.Invoke(sender);
        }

        private void OnCommandMessage(ulong sender, FastBufferReader reader)
        {
            if (!manager.IsServer || !readyClients.Contains(sender))
                return;
            PlayerCommand command;
            try { command = NetProtocol.ReadCommand(reader); }
            catch (Exception e)
            {
                Debug.LogWarning($"[Net] Битый приказ от клиента {sender}: {e.Message}");
                return;
            }
            // Номер игрока не берём из сообщения: приказ может управлять только героем отправителя.
            command.PlayerId = PlayerIdOf(sender);
            CommandReceived?.Invoke(sender, command);
        }

        private void OnSpawnMessage(ulong sender, FastBufferReader reader)
        {
            if (manager.IsServer || sender != NetworkManager.ServerClientId)
                return;
            SpawnReceived?.Invoke(NetProtocol.ReadSpawn(reader));
        }

        private void OnSnapshotMessage(ulong sender, FastBufferReader reader)
        {
            if (manager.IsServer || sender != NetworkManager.ServerClientId)
                return;
            snapshotBuffer.Clear();
            float serverTime, matchTime;
            try
            {
                reader.ReadValueSafe(out serverTime);
                reader.ReadValueSafe(out matchTime);
                reader.ReadValueSafe(out byte count);
                for (int i = 0; i < count; i++)
                    snapshotBuffer.Add(NetProtocol.ReadUnitState(reader));
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Net] Битый снимок: {e.Message}");
                return;
            }
            SnapshotReceived?.Invoke(serverTime, matchTime, snapshotBuffer);
        }

        private void OnEventsMessage(ulong sender, FastBufferReader reader)
        {
            if (manager.IsServer || sender != NetworkManager.ServerClientId)
                return;
            eventBuffer.Clear();
            try
            {
                reader.ReadValueSafe(out ushort count);
                for (int i = 0; i < count; i++)
                    eventBuffer.Add(NetProtocol.ReadEvent(reader));
            }
            catch (Exception e)
            {
                // Прочитанное до ошибки всё равно применяем: события идут по порядку.
                Debug.LogWarning($"[Net] Битая пачка событий: {e.Message}");
            }
            EventsReceived?.Invoke(eventBuffer);
        }

        private void OnHeroStatesMessage(ulong sender, FastBufferReader reader)
        {
            if (manager.IsServer || sender != NetworkManager.ServerClientId)
                return;
            int used = 0;
            try
            {
                reader.ReadValueSafe(out byte count);
                for (int i = 0; i < count; i++)
                {
                    // Объекты состояний переиспользуются между сообщениями.
                    while (heroStatePool.Count <= used) heroStatePool.Add(new NetProtocol.HeroState());
                    NetProtocol.Read(reader, heroStatePool[used]);
                    used++;
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Net] Битое состояние героев: {e.Message}");
                return;
            }
            heroStateBuffer.Clear();
            for (int i = 0; i < used; i++)
                heroStateBuffer.Add(heroStatePool[i]);
            HeroStatesReceived?.Invoke(heroStateBuffer);
        }

        private static readonly List<NetProtocol.HeroState> heroStatePool = new List<NetProtocol.HeroState>(MaxPlayers);

        private void OnErrorMessage(ulong sender, FastBufferReader reader)
        {
            if (manager.IsServer || sender != NetworkManager.ServerClientId)
                return;
            reader.ReadValueSafe(out string text);
            ErrorReceived?.Invoke(text);
        }

        // ================= Лобби =================

        /// <summary>Команда для нового игрока: где меньше людей (при равенстве — Dawn). Neutral — обе полны.</summary>
        private TeamSide PickLobbyTeam()
        {
            int dawn = CountTeam(TeamSide.Dawn), dusk = CountTeam(TeamSide.Dusk);
            if (dawn >= TeamSize && dusk >= TeamSize)
                return TeamSide.Neutral;
            if (dawn >= TeamSize) return TeamSide.Dusk;
            if (dusk >= TeamSize) return TeamSide.Dawn;
            return dusk < dawn ? TeamSide.Dusk : TeamSide.Dawn;
        }

        private int CountTeam(TeamSide team)
        {
            int n = 0;
            foreach (ClientInfo c in clients.Values)
                if (c.Team == team) n++;
            // Места вышедших из матча держатся за ними.
            foreach (ClientInfo c in departed.Values)
                if (c.Team == team) n++;
            return n;
        }

        /// <summary>Сервер: разослать состав лобби всем подключённым (и обновить у себя).</summary>
        private void BroadcastLobby()
        {
            if (manager == null || !manager.IsServer)
                return;
            lobby.Clear();
            foreach (ClientInfo c in clients.Values)
                lobby.Add(new NetProtocol.LobbyEntry
                {
                    PlayerId = c.PlayerId, ClientId = c.ClientId, Team = c.Team, Name = c.PlayerName, HeroName = c.HeroName,
                    Ready = c.Ready || c.ClientId == NetworkManager.ServerClientId, Locked = c.Locked
                });
            lobby.Sort((a, b) => a.PlayerId.CompareTo(b.PlayerId));

            var targets = new List<ulong>(MaxPlayers);
            foreach (ulong id in manager.ConnectedClientsIds)
                if (id != NetworkManager.ServerClientId && clients.ContainsKey(id))
                    targets.Add(id);
            if (targets.Count > 0)
            {
                using FastBufferWriter writer = NetProtocol.NewWriter(256, 4096);
                NetProtocol.WriteLobby(writer, phase, fillWithBots, (byte)botDifficulty, lobby);
                SendToClients(targets, NetProtocol.Lobby, writer, NetworkDelivery.ReliableFragmentedSequenced);
            }
            LobbyChanged?.Invoke();
        }

        private void OnLobbyMessage(ulong sender, FastBufferReader reader)
        {
            if (manager.IsServer || sender != NetworkManager.ServerClientId)
                return;
            try
            {
                NetProtocol.ReadLobby(reader, out NetProtocol.LobbyPhase received, out bool bots, out byte difficulty, lobby);
                phase = received;
                fillWithBots = bots;
                botDifficulty = (LastStand.Bots.BotDifficulty)Mathf.Clamp(difficulty, 0, 2);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Net] Битое сообщение лобби: {e.Message}");
                return;
            }
            LobbyChanged?.Invoke();
        }

        private void OnLobbyRequestMessage(ulong sender, FastBufferReader reader)
        {
            if (!manager.IsServer || sender == NetworkManager.ServerClientId)
                return;
            try
            {
                reader.ReadValueSafe(out byte kind);
                reader.ReadValueSafe(out byte team);
                reader.ReadValueSafe(out bool flag);
                reader.ReadValueSafe(out string hero);
                ApplyLobbyRequest(sender, (NetProtocol.LobbyRequestKind)kind, (TeamSide)team, flag, hero);
            }
            catch (Exception e)
            {
                Debug.LogWarning($"[Net] Битая просьба лобби от {sender}: {e.Message}");
            }
        }

        /// <summary>Сервер: просьба игрока — команда и «Готов» (в лобби), герой (на выборе или при входе в идущий матч).</summary>
        private void ApplyLobbyRequest(ulong clientId, NetProtocol.LobbyRequestKind kind, TeamSide team, bool flag, string hero)
        {
            if (!clients.TryGetValue(clientId, out ClientInfo info))
                return;
            switch (kind)
            {
                case NetProtocol.LobbyRequestKind.SetTeam:
                    if (phase != NetProtocol.LobbyPhase.Lobby || (team != TeamSide.Dawn && team != TeamSide.Dusk)
                        || team == info.Team || CountTeam(team) >= TeamSize)
                        return;
                    info.Team = team;
                    break;
                case NetProtocol.LobbyRequestKind.SetReady:
                    if (phase != NetProtocol.LobbyPhase.Lobby)
                        return;
                    info.Ready = flag;
                    break;
                case NetProtocol.LobbyRequestKind.LockHero:
                    // Выбор героя — после старта; в идущем матче — только тем, кто ещё не на карте.
                    if (phase == NetProtocol.LobbyPhase.Lobby || info.Locked || MatchSetup.FindHero(hero) == null)
                        return;
                    if (phase == NetProtocol.LobbyPhase.Started && readyClients.Contains(clientId))
                        return;
                    info.HeroName = hero;
                    info.Locked = true;
                    if (TryFinishPicking())
                        return;
                    break;
                default:
                    return;
            }
            BroadcastLobby();
        }

        /// <summary>Все выбрали героев — матч начинается (разошлёт лобби). true — разослано.</summary>
        private bool TryFinishPicking()
        {
            if (phase != NetProtocol.LobbyPhase.Picking)
                return false;
            foreach (ClientInfo c in clients.Values)
                if (!c.Locked)
                    return false;
            phase = NetProtocol.LobbyPhase.Started;
            Debug.Log("[Net] Все выбрали героев, матч начинается.");
            BroadcastLobby();
            return true;
        }

        private static void SendLobbyRequest(NetProtocol.LobbyRequestKind kind, TeamSide team, bool flag, string hero)
        {
            NetworkSession session = Instance;
            if (session == null || session.manager == null)
                return;
            if (session.manager.IsServer)
            {
                session.ApplyLobbyRequest(NetworkManager.ServerClientId, kind, team, flag, hero);
                return;
            }
            using FastBufferWriter writer = NetProtocol.NewWriter(64);
            writer.WriteValueSafe((byte)kind);
            writer.WriteValueSafe((byte)team);
            writer.WriteValueSafe(flag);
            writer.WriteValueSafe(hero ?? string.Empty);
            session.SendToServer(NetProtocol.LobbyRequest, writer);
        }

        /// <summary>Перейти в другую команду (если там есть место), только в лобби.</summary>
        public static void RequestTeam(TeamSide team) => SendLobbyRequest(NetProtocol.LobbyRequestKind.SetTeam, team, false, null);

        /// <summary>«Готов» / «Не готов» в лобби.</summary>
        public static void RequestReady(bool ready) => SendLobbyRequest(NetProtocol.LobbyRequestKind.SetReady, TeamSide.Neutral, ready, null);

        /// <summary>Подтвердить героя (имя HeroDefinition.heroName) на этапе выбора.</summary>
        public static void LockHero(string heroName) => SendLobbyRequest(NetProtocol.LobbyRequestKind.LockHero, TeamSide.Neutral, true, heroName);

        /// <summary>Хост: можно начинать — все, кроме хоста, нажали «Готов».</summary>
        public static bool AllReady
        {
            get
            {
                if (Instance == null || !IsServer)
                    return false;
                foreach (ClientInfo c in Instance.clients.Values)
                    if (c.ClientId != NetworkManager.ServerClientId && !c.Ready)
                        return false;
                return true;
            }
        }

        /// <summary>Хост: начать игру — все переходят к выбору героев, состав больше не меняется.</summary>
        public static bool BeginPicking()
        {
            NetworkSession session = Instance;
            if (session == null || session.manager == null || !session.manager.IsServer
                || phase != NetProtocol.LobbyPhase.Lobby || !AllReady)
                return false;
            phase = NetProtocol.LobbyPhase.Picking;
            Debug.Log("[Net] Хост начал игру: выбор героев.");
            session.BroadcastLobby();
            return true;
        }

        /// <summary>Хост: команда, выбранная им в лобби.</summary>
        public static TeamSide HostTeam =>
            Instance != null && Instance.clients.TryGetValue(NetworkManager.ServerClientId, out ClientInfo host) ? host.Team : TeamSide.Dawn;

        // ---------- Отправка ----------

        public void SendToServer(string message, FastBufferWriter writer, NetworkDelivery delivery = NetworkDelivery.ReliableSequenced)
        {
            if (manager != null && manager.IsConnectedClient && !manager.IsServer)
                manager.CustomMessagingManager.SendNamedMessage(message, NetworkManager.ServerClientId, writer, delivery);
        }

        /// <summary>
        /// Сервер → клиент. По умолчанию — надёжно, по порядку, с разбиением больших сообщений: все надёжные
        /// сообщения сервера (герои, события, состояния) идут одним способом доставки, чтобы не обгоняли друг друга.
        /// </summary>
        public void SendToClient(ulong clientId, string message, FastBufferWriter writer, NetworkDelivery delivery = NetworkDelivery.ReliableFragmentedSequenced)
        {
            if (manager != null && manager.IsServer && clientId != NetworkManager.ServerClientId)
                manager.CustomMessagingManager.SendNamedMessage(message, clientId, writer, delivery);
        }

        public void SendToClients(IReadOnlyList<ulong> clientIds, string message, FastBufferWriter writer, NetworkDelivery delivery)
        {
            if (manager != null && manager.IsServer && clientIds.Count > 0)
                manager.CustomMessagingManager.SendNamedMessage(message, clientIds, writer, delivery);
        }
    }
}
