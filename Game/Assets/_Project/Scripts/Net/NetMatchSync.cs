using System;
using System.Collections.Generic;
using LastStand.Controls;
using LastStand.Core;
using LastStand.Heroes;
using LastStand.Map;
using LastStand.Match;
using LastStand.Units;
using Unity.Netcode;
using UnityEngine;

namespace LastStand.Net
{
    /// <summary>
    /// Связывает матч с сетевой сессией. Добавляется MatchBootstrap, когда идёт сетевая игра.
    ///
    /// Сервер (хост): на каждого готового клиента создаёт участника и его героя, исполняет приказы клиентов
    /// через PlayerCommandExecutor (тот же путь, что и у локального игрока) и ~20 раз в секунду рассылает
    /// положение героев. Ошибки приказов отправляет игроку.
    ///
    /// Клиент: сообщает серверу, что карта загружена; создаёт копии героев, которых присылает сервер;
    /// свои приказы отправляет на сервер (PlayerCommands.Channel). Сам героев не двигает.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class NetMatchSync : MonoBehaviour
    {
        /// <summary>Как часто сервер рассылает положение героев, раз в секунду.</summary>
        private const float SnapshotRate = 20f;

        private MatchManager match;
        private MatchBootstrap bootstrap;
        private bool isServer;
        private float nextSnapshot;
        private readonly List<ulong> sendList = new List<ulong>(8);
        private readonly Dictionary<HeroController, Action<string>> errorHooks = new Dictionary<HeroController, Action<string>>();
        private readonly Dictionary<int, NetHeroReplica> replicas = new Dictionary<int, NetHeroReplica>();

        // Часы клиента: разница между своим временем и временем сервера (минимальная задержка).
        private float clockOffset;
        private bool hasClock;

        public static NetMatchSync Instance { get; private set; }

        /// <summary>Клиент: оценка текущего времени сервера (Time.unscaledTime сервера).</summary>
        public float ServerNow => Time.unscaledTime - clockOffset;

        private void Awake()
        {
            Instance = this;
            match = GetComponent<MatchManager>();
            bootstrap = GetComponent<MatchBootstrap>();
        }

        private void Start()
        {
            if (!NetworkSession.IsActive || match == null || bootstrap == null)
            {
                enabled = false;
                return;
            }

            isServer = NetworkSession.IsServer;
            if (isServer)
            {
                NetworkSession.ClientReady += OnClientReady;
                NetworkSession.ClientLeft += OnClientLeft;
                NetworkSession.CommandReceived += OnCommand;
                PlayerCommandExecutor.Rejected += OnRejected;
                // Клиенты, которые успели загрузиться раньше хоста.
                foreach (ulong clientId in new List<ulong>(NetworkSession.Instance.ReadyClients))
                    OnClientReady(clientId);
            }
            else
            {
                NetworkSession.SpawnReceived += OnSpawn;
                NetworkSession.SnapshotReceived += OnSnapshot;
                NetworkSession.ErrorReceived += OnServerError;
                NetworkSession.Disconnected += OnDisconnected;
                PlayerCommands.Channel = new NetworkCommandChannel();

                using FastBufferWriter writer = NetProtocol.NewWriter(8);
                NetworkSession.Instance.SendToServer(NetProtocol.Ready, writer);
            }
        }

        private void OnDestroy()
        {
            NetworkSession.ClientReady -= OnClientReady;
            NetworkSession.ClientLeft -= OnClientLeft;
            NetworkSession.CommandReceived -= OnCommand;
            PlayerCommandExecutor.Rejected -= OnRejected;
            NetworkSession.SpawnReceived -= OnSpawn;
            NetworkSession.SnapshotReceived -= OnSnapshot;
            NetworkSession.ErrorReceived -= OnServerError;
            NetworkSession.Disconnected -= OnDisconnected;
            foreach (var pair in errorHooks)
                if (pair.Key != null) pair.Key.OrderError -= pair.Value;
            errorHooks.Clear();
            if (!isServer)
                PlayerCommands.Channel = null;
            if (Instance == this)
                Instance = null;
        }

        private void Update()
        {
            if (!isServer || !NetworkSession.IsServer)
                return;
            if (Time.unscaledTime < nextSnapshot)
                return;
            nextSnapshot = Time.unscaledTime + 1f / SnapshotRate;
            SendSnapshot();
        }

        // ================= Сервер =================

        private void OnClientReady(ulong clientId)
        {
            NetworkSession session = NetworkSession.Instance;
            if (session == null || !session.TryGetClient(clientId, out NetworkSession.ClientInfo info))
                return;

            int playerId = NetworkSession.PlayerIdOf(clientId);
            MatchPlayer player = match.PlayerById(playerId);
            if (player == null)
            {
                player = match.AddPlayer(new MatchPlayer
                {
                    Id = playerId, Name = info.PlayerName, Team = PickTeam(), IsLocal = false
                });
                HeroDefinition def = MatchSetup.FindHero(info.HeroName);
                if (def == null && match.Config != null) def = match.Config.playerHero;
                Unit hero = bootstrap.SpawnHero(player, def);
                HookErrors(player, hero);
                Debug.Log($"[Net] Игрок {player} получил героя {(def != null ? def.heroName : "—")}.");
            }

            // Новому клиенту — все герои (включая его), остальным — только новый.
            foreach (MatchPlayer p in match.Players)
                if (p.Hero != null)
                    SendSpawn(clientId, p, p == player);
            foreach (ulong other in session.ReadyClients)
                if (other != clientId && player.Hero != null)
                    SendSpawn(other, player, false);
        }

        private void OnClientLeft(ulong clientId)
        {
            MatchPlayer player = match.PlayerById(NetworkSession.PlayerIdOf(clientId));
            if (player == null || player.Hero == null)
                return;
            // Герой остаётся на карте и стоит на месте (переподключение — шаг 5).
            var controller = player.Hero.GetComponent<HeroController>();
            if (controller != null) controller.IssueStop();
            Debug.Log($"[Net] {player} вышел из игры, его герой остановлен.");
        }

        private void OnCommand(ulong clientId, PlayerCommand command) => PlayerCommandExecutor.Execute(command);

        /// <summary>Команда с меньшим числом людей; при равенстве — Dusk (хост играет за Dawn).</summary>
        private TeamSide PickTeam()
        {
            int dawn = 0, dusk = 0;
            foreach (MatchPlayer p in match.Players)
            {
                if (p.Team == TeamSide.Dawn) dawn++;
                else if (p.Team == TeamSide.Dusk) dusk++;
            }
            return dusk <= dawn ? TeamSide.Dusk : TeamSide.Dawn;
        }

        private void SendSpawn(ulong clientId, MatchPlayer player, bool isYou)
        {
            Unit hero = player.Hero;
            using FastBufferWriter writer = NetProtocol.NewWriter(128);
            NetProtocol.Write(writer, new NetProtocol.HeroSpawn
            {
                PlayerId = player.Id,
                UnitId = hero.Id,
                Team = (byte)player.Team,
                IsYou = isYou,
                HeroName = player.HeroDefinition != null ? player.HeroDefinition.heroName : string.Empty,
                PlayerName = player.Name,
                Position = hero.transform.position,
                Yaw = hero.transform.eulerAngles.y
            });
            NetworkSession.Instance.SendToClient(clientId, NetProtocol.Spawn, writer);
        }

        private void SendSnapshot()
        {
            NetworkSession session = NetworkSession.Instance;
            if (session == null || session.ReadyClients.Count == 0)
                return;
            sendList.Clear();
            sendList.AddRange(session.ReadyClients);

            int count = 0;
            foreach (MatchPlayer p in match.Players)
                if (p.Hero != null) count++;
            count = Mathf.Min(count, byte.MaxValue);

            using FastBufferWriter writer = NetProtocol.NewWriter(8 + count * NetProtocol.SnapshotEntrySize,
                8 + byte.MaxValue * NetProtocol.SnapshotEntrySize);
            writer.WriteValueSafe(Time.unscaledTime);
            writer.WriteValueSafe((byte)count);
            int written = 0;
            foreach (MatchPlayer p in match.Players)
            {
                Unit hero = p.Hero;
                if (hero == null || written >= count)
                    continue;
                var motor = hero.GetComponent<UnitMotor>();
                Vector3 v = motor != null ? motor.Velocity : Vector3.zero;
                NetProtocol.Write(writer, new NetProtocol.HeroState
                {
                    UnitId = hero.Id,
                    Position = hero.transform.position,
                    Yaw = hero.transform.eulerAngles.y,
                    FlatVelocity = new Vector2(v.x, v.z)
                });
                written++;
            }
            // Положение устаревает быстро: потерянный снимок не переотправляется.
            session.SendToClients(sendList, NetProtocol.Snapshot, writer, NetworkDelivery.UnreliableSequenced);
        }

        // ---------- Ошибки приказов → игроку ----------

        private void HookErrors(MatchPlayer player, Unit hero)
        {
            var controller = hero != null ? hero.GetComponent<HeroController>() : null;
            if (controller == null || errorHooks.ContainsKey(controller))
                return;
            Action<string> forward = text => SendError(player, text);
            controller.OrderError += forward;
            errorHooks[controller] = forward;
        }

        private void OnRejected(MatchPlayer player, string reason)
        {
            if (player != null && !player.IsLocal && !player.IsBot)
                SendError(player, reason);
        }

        /// <summary>Сервер: отправить игроку текст ошибки приказа.</summary>
        internal static void SendError(MatchPlayer player, string text)
        {
            if (player == null || player.IsLocal || string.IsNullOrEmpty(text) || !NetworkSession.IsServer)
                return;
            using FastBufferWriter writer = NetProtocol.NewWriter(64);
            writer.WriteValueSafe(text);
            NetworkSession.Instance.SendToClient(NetworkSession.ClientIdOf(player.Id), NetProtocol.Error, writer);
        }

        // ================= Клиент =================

        private void OnSpawn(NetProtocol.HeroSpawn s)
        {
            if (match.PlayerById(s.PlayerId) != null)
                return;

            MatchPlayer player = match.AddPlayer(new MatchPlayer
            {
                Id = s.PlayerId,
                Name = s.PlayerName,
                Team = (TeamSide)s.Team,
                IsLocal = s.IsYou,
                AutoAttack = GameSettings.AutoAttack
            });
            HeroDefinition def = MatchSetup.FindHero(s.HeroName);
            if (def == null && match.Config != null) def = match.Config.playerHero;

            if (s.IsYou)
                bootstrap.InitializeLocalView(player);
            Unit hero = bootstrap.SpawnHero(player, def, replica: true, s.Position, Quaternion.Euler(0f, s.Yaw, 0f));
            if (hero == null)
                return;
            if (hero.Id != s.UnitId)
            {
                Debug.LogWarning($"[Net] Номер героя не совпал с сервером ({hero.Id} ≠ {s.UnitId}), беру серверный.");
                UnitRegistry.Reassign(hero, s.UnitId);
            }
            var replica = hero.GetComponent<NetHeroReplica>();
            if (replica != null)
            {
                replica.Bind(this);
                replica.Push(hasClock ? ServerNow : 0f, s.Position, s.Yaw, Vector2.zero, snap: true);
                replicas[hero.Id] = replica;
            }
            Debug.Log($"[Net] Появился герой {hero.name}{(s.IsYou ? " (ваш)" : "")}.");
        }

        private void OnSnapshot(float serverTime, List<NetProtocol.HeroState> states)
        {
            float sample = Time.unscaledTime - serverTime;
            // Минимум задержки + медленный дрейф вверх, чтобы пережить рост пинга.
            clockOffset = hasClock ? Mathf.Min(sample, clockOffset + 0.002f) : sample;
            hasClock = true;

            for (int i = 0; i < states.Count; i++)
            {
                NetProtocol.HeroState st = states[i];
                if (replicas.TryGetValue(st.UnitId, out NetHeroReplica replica) && replica != null)
                    replica.Push(serverTime, st.Position, st.Yaw, st.FlatVelocity, snap: false);
            }
        }

        private void OnServerError(string text)
        {
            if (PlayerCommander.Instance != null)
                PlayerCommander.Instance.ShowServerError(text);
        }

        private void OnDisconnected(string reason)
        {
            Debug.LogWarning($"[Net] Связь с хостом потеряна: {reason}. Возврат в меню.");
            if (match != null)
                match.ExitToMenu();
        }
    }

    /// <summary>Клиент: приказы игрока уходят на сервер, здесь не исполняются.</summary>
    public sealed class NetworkCommandChannel : IPlayerCommandChannel
    {
        public void Send(in PlayerCommand command)
        {
            NetworkSession session = NetworkSession.Instance;
            if (session == null)
                return;
            using FastBufferWriter writer = NetProtocol.NewWriter(64);
            NetProtocol.Write(writer, command);
            session.SendToServer(NetProtocol.Command, writer);
        }
    }
}
