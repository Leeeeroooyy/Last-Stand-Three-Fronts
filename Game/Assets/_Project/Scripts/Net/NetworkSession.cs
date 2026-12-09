using System;
using System.Collections.Generic;
using System.Net;
using LastStand.Core;
using LastStand.Match;
using Unity.Netcode;
using Unity.Netcode.Transports.UTP;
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
            public string HeroName;
            public string PlayerName;
        }

        private NetworkManager manager;
        private UnityTransport transport;
        private bool messagesRegistered;
        private bool shuttingDown;
        private readonly Dictionary<ulong, ClientInfo> clients = new Dictionary<ulong, ClientInfo>();
        private readonly HashSet<ulong> readyClients = new HashSet<ulong>();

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

        /// <summary>Номер игрока в матче по номеру подключения (хост — 1, клиенты — 2, 3…).</summary>
        public static int PlayerIdOf(ulong clientId) => (int)clientId + HostPlayerId;
        /// <summary>Номер подключения по номеру игрока.</summary>
        public static ulong ClientIdOf(int playerId) => (ulong)(playerId - HostPlayerId);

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

        private static readonly List<NetProtocol.UnitState> snapshotBuffer = new List<NetProtocol.UnitState>(NetProtocol.SnapshotUnitsPerMessage);
        private static readonly List<NetProtocol.GameEvent> eventBuffer = new List<NetProtocol.GameEvent>(64);
        private static readonly List<NetProtocol.HeroState> heroStateBuffer = new List<NetProtocol.HeroState>(MaxPlayers);

        private static readonly string[] MessageNames =
        {
            NetProtocol.Ready, NetProtocol.Command, NetProtocol.Spawn, NetProtocol.Snapshot,
            NetProtocol.Events, NetProtocol.HeroStates, NetProtocol.Error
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
        }

        // ================= Запуск =================

        /// <summary>Создать игру: этот компьютер — сервер и игрок. Слушает порт на всех сетевых адресах.</summary>
        public static bool StartHost(ushort port, out string error)
        {
            Shutdown();
            NetworkSession session = Create();
            session.transport.SetConnectionData("127.0.0.1", port, "0.0.0.0");
            session.manager.NetworkConfig.ConnectionData = Array.Empty<byte>();
            if (!session.manager.StartHost())
            {
                error = $"Can't host on port {port}";
                session.Close();
                return false;
            }
            session.RegisterMessages();
            GamePause.FreezesTime = false;
            MatchSetup.Mode = MatchMode.Host;
            error = null;
            Debug.Log($"[Net] Хост запущен, порт {port}.");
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

            NetworkSession session = Create();
            session.transport.SetConnectionData(ip, port);
            session.manager.NetworkConfig.ConnectionData = NetProtocol.WriteJoinRequest(new NetProtocol.JoinRequest
            {
                Version = NetProtocol.Version, HeroName = heroName, PlayerName = playerName
            });
            if (!session.manager.StartClient())
            {
                error = $"Can't connect to {ip}:{port}";
                session.Close();
                return false;
            }
            session.RegisterMessages();
            GamePause.FreezesTime = false;
            MatchSetup.Mode = MatchMode.Client;
            LastDisconnectReason = null;
            error = null;
            Debug.Log($"[Net] Подключение к {ip}:{port}…");
            return true;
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
            PlayerCommands.Channel = null; // снова локальный канал
            GamePause.FreezesTime = true;
            MatchSetup.Mode = MatchMode.Offline;
            if (Instance == this)
                Instance = null;
            Destroy(gameObject);
            Debug.Log("[Net] Сессия закрыта.");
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
            if (clients.Count + 1 >= MaxPlayers)
            {
                Refuse(response, "The game is full");
                return;
            }
            if (MatchSetup.FindHero(join.HeroName) == null)
            {
                Refuse(response, $"Unknown hero: {join.HeroName}");
                return;
            }

            string name = string.IsNullOrWhiteSpace(join.PlayerName) ? $"Player {PlayerIdOf(request.ClientNetworkId)}" : join.PlayerName.Trim();
            if (name.Length > 24) name = name.Substring(0, 24);
            clients[request.ClientNetworkId] = new ClientInfo
            {
                ClientId = request.ClientNetworkId, HeroName = join.HeroName, PlayerName = name
            };
            response.Approved = true;
            Debug.Log($"[Net] Принят клиент {request.ClientNetworkId}: {name}, герой {join.HeroName}.");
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
                return;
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
                if (clientId == NetworkManager.ServerClientId)
                    return;
                clients.Remove(clientId);
                readyClients.Remove(clientId);
                Debug.Log($"[Net] Клиент {clientId} отключился.");
                ClientLeft?.Invoke(clientId);
                return;
            }

            // Клиент: отключили нас (или не приняли).
            string reason = manager.DisconnectReason;
            LastDisconnectReason = string.IsNullOrEmpty(reason) ? "Connection lost" : reason;
            Debug.LogWarning($"[Net] Отключено от сервера: {LastDisconnectReason}");
            Action<string> handler = Disconnected;
            Close();
            handler?.Invoke(LastDisconnectReason);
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
