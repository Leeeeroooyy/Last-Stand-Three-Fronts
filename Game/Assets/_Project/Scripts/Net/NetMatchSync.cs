using System;
using System.Collections.Generic;
using LastStand.Abilities;
using LastStand.Bots;
using LastStand.Controls;
using LastStand.Core;
using LastStand.Creeps;
using LastStand.Economy;
using LastStand.Heroes;
using LastStand.Map;
using LastStand.Match;
using LastStand.Units;
using LastStand.Vision;
using Unity.Netcode;
using UnityEngine;

namespace LastStand.Net
{
    /// <summary>
    /// Связывает матч с сетевой сессией. Добавляется MatchBootstrap, когда идёт сетевая игра.
    ///
    /// Сервер (хост) ведёт весь бой: на каждого готового клиента создаёт участника и его героя, исполняет
    /// приказы клиентов через PlayerCommandExecutor (тот же путь, что и у локального игрока) и рассылает:
    /// — события боя (появление крипов и нейтралов, смерти, возрождения, атаки, способности, свиток, погода);
    /// — снимки мира ~20 раз в секунду (положение, здоровье и мана всех юнитов, время матча);
    /// — состояние героев 2 раза в секунду (уровень, опыт, способности, предметы; золото — только владельцу).
    ///
    /// Клиент только показывает мир: создаёт копии юнитов по событиям сервера, двигает их по снимкам,
    /// повторяет атаки и способности ради анимации и эффектов (урон по копиям не проходит — его считает сервер).
    /// Свои приказы отправляет на сервер (PlayerCommands.Channel).
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(100)]
    public sealed class NetMatchSync : MonoBehaviour
    {
        /// <summary>Как часто сервер рассылает снимки мира, раз в секунду.</summary>
        private const float SnapshotRate = 20f;
        /// <summary>Как часто сервер рассылает состояние героев, раз в секунду.</summary>
        private const float HeroStateRate = 2f;
        /// <summary>Неподвижные юниты (постройки) без изменений отправляются не чаще этого, с.</summary>
        private const float StaticRefresh = 1f;
        /// <summary>Погода повторяется с этим интервалом на случай смены без события (отладка), с.</summary>
        private const float WeatherRefresh = 5f;
        /// <summary>Сколько байт событий кладём в одно сообщение.</summary>
        private const int EventBytesPerMessage = 1100;
        /// <summary>Клиент: если снимки дольше этого говорят «мёртв»/«жив» вопреки событиям — верим снимкам, с.</summary>
        private const float AliveMismatchTolerance = 0.6f;

        private MatchManager match;
        private MatchBootstrap bootstrap;
        private bool isServer;
        private bool started;

        public static NetMatchSync Instance { get; private set; }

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

            started = true;
            isServer = NetworkSession.IsServer;
            if (isServer)
                StartServer();
            else
                StartClient();
        }

        private void OnDestroy()
        {
            if (started)
            {
                if (isServer) StopServer();
                else StopClient();
            }
            if (Instance == this)
                Instance = null;
        }

        private void LateUpdate()
        {
            if (!started || !NetworkSession.IsActive)
                return;
            if (isServer)
                ServerLateUpdate();
            else
            {
                ExpireTelegraphs();
                SampleRoundTrip();
            }
        }

        /// <summary>Аргумент -nopredict: свой герой как остальные, только по снимкам (для сравнения).</summary>
        private static bool NoPrediction => Array.IndexOf(Environment.GetCommandLineArgs(), "-nopredict") >= 0;

        // =====================================================================
        // Сервер
        // =====================================================================

        /// <summary>Сколько секунд юнит остаётся «известным» команде после выхода из её обзора (без мигания на краю).</summary>
        private const float VisionGrace = 1f;
        private const int TeamCount = 2;

        /// <summary>Событие боя и команды, которым его можно показать (бит 0 — Dawn, бит 1 — Dusk).</summary>
        private struct PendingEvent
        {
            public NetProtocol.GameEvent Event;
            public byte Mask;
        }

        private const byte AllTeams = 0b11;

        private readonly List<ulong> sendList = new List<ulong>(8);
        private readonly List<ulong>[] teamClients = { new List<ulong>(3), new List<ulong>(3) };
        private readonly Dictionary<HeroController, Action<string>> errorHooks = new Dictionary<HeroController, Action<string>>();
        private readonly List<PendingEvent> pendingEvents = new List<PendingEvent>(64);
        private readonly List<NetProtocol.GameEvent> eventScratch = new List<NetProtocol.GameEvent>(64);
        /// <summary>Живые крипы и нейтралы: как их создать у клиента.</summary>
        private readonly Dictionary<int, NetProtocol.GameEvent> spawnedUnits = new Dictionary<int, NetProtocol.GameEvent>(128);
        /// <summary>Крипы и нейтралы, которые клиенты команды сейчас знают (им отправлено появление).</summary>
        private readonly HashSet<int>[] known = { new HashSet<int>(), new HashSet<int>() };
        /// <summary>Когда команда последний раз видела чужой юнит (Time.unscaledTime).</summary>
        private readonly Dictionary<int, float>[] lastSeen = { new Dictionary<int, float>(256), new Dictionary<int, float>(256) };
        private readonly Dictionary<int, float>[] sentHealth = { new Dictionary<int, float>(256), new Dictionary<int, float>(256) };
        private readonly Dictionary<Unit, UnitMotor> motors = new Dictionary<Unit, UnitMotor>(256);
        private readonly List<NetProtocol.UnitState> stateBuffer = new List<NetProtocol.UnitState>(256);
        private readonly List<int> idScratch = new List<int>(64);
        private readonly NetProtocol.HeroState heroState = new NetProtocol.HeroState();
        private float nextSnapshot;
        private float nextStaticRefresh;
        private float nextHeroStates;
        private float nextWeatherRefresh;
        private bool weatherDirty;

        private static TeamSide SideOf(int team) => team == 0 ? TeamSide.Dawn : TeamSide.Dusk;
        private static int TeamIndex(TeamSide side) => side == TeamSide.Dawn ? 0 : side == TeamSide.Dusk ? 1 : -1;

        private void StartServer()
        {
            NetworkSession.ClientReady += OnClientReady;
            NetworkSession.ClientLeft += OnClientLeft;
            NetworkSession.CommandReceived += OnCommand;
            PlayerCommandExecutor.Rejected += OnRejected;

            CreepWaveSpawner.CreepSpawned += OnCreepSpawned;
            NeutralCampManager.NeutralSpawned += OnNeutralSpawned;
            UnitRegistry.Unregistered += OnUnitUnregistered;
            Unit.AnyDied += OnUnitDied;
            Unit.AnyRevived += OnUnitRevived;
            UnitAttack.AnyWindupStarted += OnWindupStarted;
            UnitAttack.AnyWindupCancelled += OnWindupCancelled;
            HeroController.AnyCastBegan += OnCastBegan;
            HeroAbilities.AnyCommitted += OnAbilityCommitted;
            HeroTeleport.Started += OnTeleportStarted;
            HeroTeleport.Arrived += OnTeleportArrived;
            HeroTeleport.Interrupted += OnTeleportInterrupted;
            WeatherSystem.Changed += OnWeatherChanged;
            WeatherSystem.WarningIssued += OnWeatherWarning;
            WeatherSystem.LightningMarked += OnLightningMarked;
            Unit.AnyStatusApplied += OnStatusApplied;
            Unit.AnyStatusRemoved += OnStatusRemoved;
            HeroProgression.AnyGoldGained += OnGoldGained;
            GoldDrop.Awarded += OnGoldCoins;
            NeutralAbilities.AnyVisual += OnNeutralVisual;
            SoulPath.SoulAppeared += OnSoulAppeared;
            SoulPath.ShrineReached += OnShrineReached;
            BuildVfxIndex();

            // Клиенты, которые успели загрузиться раньше хоста.
            foreach (ulong clientId in new List<ulong>(NetworkSession.Instance.ReadyClients))
                OnClientReady(clientId);
        }

        private void StopServer()
        {
            NetworkSession.ClientReady -= OnClientReady;
            NetworkSession.ClientLeft -= OnClientLeft;
            NetworkSession.CommandReceived -= OnCommand;
            PlayerCommandExecutor.Rejected -= OnRejected;

            CreepWaveSpawner.CreepSpawned -= OnCreepSpawned;
            NeutralCampManager.NeutralSpawned -= OnNeutralSpawned;
            UnitRegistry.Unregistered -= OnUnitUnregistered;
            Unit.AnyDied -= OnUnitDied;
            Unit.AnyRevived -= OnUnitRevived;
            UnitAttack.AnyWindupStarted -= OnWindupStarted;
            UnitAttack.AnyWindupCancelled -= OnWindupCancelled;
            HeroController.AnyCastBegan -= OnCastBegan;
            HeroAbilities.AnyCommitted -= OnAbilityCommitted;
            HeroTeleport.Started -= OnTeleportStarted;
            HeroTeleport.Arrived -= OnTeleportArrived;
            HeroTeleport.Interrupted -= OnTeleportInterrupted;
            WeatherSystem.Changed -= OnWeatherChanged;
            WeatherSystem.WarningIssued -= OnWeatherWarning;
            WeatherSystem.LightningMarked -= OnLightningMarked;
            Unit.AnyStatusApplied -= OnStatusApplied;
            Unit.AnyStatusRemoved -= OnStatusRemoved;
            HeroProgression.AnyGoldGained -= OnGoldGained;
            GoldDrop.Awarded -= OnGoldCoins;
            NeutralAbilities.AnyVisual -= OnNeutralVisual;
            SoulPath.SoulAppeared -= OnSoulAppeared;
            SoulPath.ShrineReached -= OnShrineReached;

            foreach (var pair in errorHooks)
                if (pair.Key != null) pair.Key.OrderError -= pair.Value;
            errorHooks.Clear();
        }

        private void ServerLateUpdate()
        {
            NetworkSession session = NetworkSession.Instance;
            if (session == null)
                return;
            sendList.Clear();
            sendList.AddRange(session.ReadyClients);
            teamClients[0].Clear();
            teamClients[1].Clear();
            foreach (ulong clientId in sendList)
            {
                int team = ClientTeam(clientId);
                if (team >= 0) teamClients[team].Add(clientId);
            }

            if (weatherDirty || Time.unscaledTime >= nextWeatherRefresh)
            {
                weatherDirty = false;
                nextWeatherRefresh = Time.unscaledTime + WeatherRefresh;
                if (TryMakeWeatherState(out NetProtocol.GameEvent weather))
                    Queue(weather, AllTeams);
            }

            bool snapshotDue = Time.unscaledTime >= nextSnapshot;
            if (snapshotDue)
            {
                nextSnapshot = Time.unscaledTime + 1f / SnapshotRate;
                // Кто кого видит — до отправки событий: появление крипа должно уйти раньше снимка с ним.
                UpdateKnowledge();
            }

            // События — каждый кадр (порядок важен: появление крипа раньше его первой атаки).
            FlushEvents();

            if (sendList.Count == 0)
                return;

            if (snapshotDue)
            {
                bool refreshStatic = Time.unscaledTime >= nextStaticRefresh;
                if (refreshStatic)
                    nextStaticRefresh = Time.unscaledTime + StaticRefresh;
                for (int team = 0; team < TeamCount; team++)
                    if (teamClients[team].Count > 0)
                        SendSnapshot(teamClients[team], team, refreshStatic, broadcast: true);
            }

            if (Time.unscaledTime >= nextHeroStates)
            {
                nextHeroStates = Time.unscaledTime + 1f / HeroStateRate;
                foreach (ulong clientId in sendList)
                    SendHeroStates(clientId);
            }
        }

        /// <summary>Номер команды клиента (0 — Dawn, 1 — Dusk), -1 — ещё нет героя.</summary>
        private int ClientTeam(ulong clientId)
        {
            MatchPlayer player = match.PlayerById(NetworkSession.PlayerIdOf(clientId));
            return player != null ? TeamIndex(player.Team) : -1;
        }

        // ---------- Туман войны: кто что видит ----------

        /// <summary>Команда видит юнит сейчас: свой — всегда, чужой — по сетке тумана сервера.</summary>
        private static bool Sees(int team, Unit u)
        {
            TeamSide side = SideOf(team);
            if (u.Team == side)
                return true;
            FogOfWar fog = FogOfWar.Instance;
            return fog == null || fog.IsUnitVisibleTo(side, u);
        }

        /// <summary>Юнит можно показывать команде: виден сейчас или был виден меньше VisionGrace назад.</summary>
        private bool Relevant(int team, Unit u)
        {
            if (u == null)
                return false;
            if (Sees(team, u))
                return true;
            return lastSeen[team].TryGetValue(u.Id, out float seen) && Time.unscaledTime - seen < VisionGrace;
        }

        private byte MaskOf(Unit u)
        {
            byte mask = 0;
            for (int team = 0; team < TeamCount; team++)
                if (Relevant(team, u))
                    mask |= (byte)(1 << team);
            return mask;
        }

        /// <summary>
        /// Обновляет, кого видит каждая команда. Крипы и нейтралы, вошедшие в обзор, появляются у клиентов
        /// команды; вышедшие из обзора — удаляются (клиент не знает, где они). Героев и постройки клиент
        /// знает всегда, но их положение и здоровье приходят, только пока они видны.
        /// </summary>
        private void UpdateKnowledge()
        {
            float now = Time.unscaledTime;
            IReadOnlyList<Unit> all = UnitRegistry.All;
            for (int team = 0; team < TeamCount; team++)
            {
                TeamSide side = SideOf(team);
                Dictionary<int, float> seen = lastSeen[team];
                for (int i = 0; i < all.Count; i++)
                {
                    Unit u = all[i];
                    if (u != null && u.Id != 0 && u.Team != side && Sees(team, u))
                        seen[u.Id] = now;
                }

                HashSet<int> set = known[team];
                byte bit = (byte)(1 << team);
                foreach (var pair in spawnedUnits)
                {
                    Unit u = UnitRegistry.Find(pair.Key);
                    if (u == null || !u.IsAlive || set.Contains(pair.Key) || !Relevant(team, u))
                        continue;
                    set.Add(pair.Key);
                    Queue(CurrentSpawn(pair.Value, u), bit);
                }

                idScratch.Clear();
                foreach (int id in set)
                {
                    Unit u = UnitRegistry.Find(id);
                    if (u == null || !u.IsAlive || !Relevant(team, u))
                        idScratch.Add(id);
                }
                foreach (int id in idScratch)
                {
                    set.Remove(id);
                    Unit u = UnitRegistry.Find(id);
                    // Мёртвых убирает событие смерти, здесь — только ушедших в туман.
                    if (u != null && u.IsAlive)
                        Queue(new NetProtocol.GameEvent { Type = NetProtocol.EventType.Despawn, Unit = id }, bit);
                }
            }
        }

        private static NetProtocol.GameEvent CurrentSpawn(NetProtocol.GameEvent e, Unit u)
        {
            e.Point = u.transform.position;
            e.F = u.transform.eulerAngles.y;
            return e;
        }

        // ---------- Подключения ----------

        private void OnClientReady(ulong clientId)
        {
            NetworkSession session = NetworkSession.Instance;
            if (session == null || !session.TryGetClient(clientId, out NetworkSession.ClientInfo info))
                return;

            int playerId = NetworkSession.PlayerIdOf(clientId);
            MatchPlayer player = match.PlayerById(playerId);
            if (player == null)
            {
                // Команду выбрали в лобби; без лобби (подключение посреди матча) — туда, где меньше людей.
                TeamSide team = info.Team == TeamSide.Dawn || info.Team == TeamSide.Dusk ? info.Team : PickTeam();
                // Команда уже полная (ботов ставили на пустые места) — бот уступает место человеку.
                if (PlayersInTeam(team) >= MatchSetup.TeamSize && MatchBots.RemoveOne(match, team, out MatchPlayer bot) && bot.Hero != null)
                    Queue(new NetProtocol.GameEvent { Type = NetProtocol.EventType.Despawn, Unit = bot.Hero.Id }, AllTeams);
                player = match.AddPlayer(new MatchPlayer
                {
                    Id = playerId, Name = info.PlayerName, Team = team, IsLocal = false
                });
                HeroDefinition def = MatchSetup.FindHero(info.HeroName);
                if (def == null && match.Config != null) def = match.Config.playerHero;
                Unit hero = bootstrap.SpawnHero(player, def);
                HookErrors(player, hero);
                Debug.Log($"[Net] Игрок {player} получил героя {(def != null ? def.heroName : "—")}.");
            }
            else
            {
                // Пока игрока не было, его героем играл бот.
                BotBrain.Detach(player.Hero);
                Debug.Log($"[Net] Игрок {player} вернулся к своему герою.");
            }

            // Новому клиенту — все герои (включая его), остальным — только новый.
            foreach (MatchPlayer p in match.Players)
                if (p.Hero != null)
                    SendSpawn(clientId, p, p == player);
            foreach (ulong other in session.ReadyClients)
                if (other != clientId && player.Hero != null)
                    SendSpawn(other, player, false);

            // Мир на момент подключения: крипы и нейтралы, которых видит его команда, погода.
            // Смерти построек и героев клиент увидит по первым снимкам.
            int clientTeam = TeamIndex(player.Team);
            eventScratch.Clear();
            if (clientTeam >= 0)
            {
                foreach (var pair in spawnedUnits)
                {
                    Unit u = UnitRegistry.Find(pair.Key);
                    if (u == null || !u.IsAlive || !Relevant(clientTeam, u))
                        continue;
                    known[clientTeam].Add(pair.Key);
                    eventScratch.Add(CurrentSpawn(pair.Value, u));
                }
            }
            if (TryMakeWeatherState(out NetProtocol.GameEvent weather))
                eventScratch.Add(weather);
            var single = new List<ulong>(1) { clientId };
            if (eventScratch.Count > 0)
                SendEvents(single, eventScratch);
            if (clientTeam >= 0)
                SendSnapshot(single, clientTeam, refreshStatic: true, broadcast: false);
            SendHeroStates(clientId);
        }

        private void OnClientLeft(ulong clientId)
        {
            MatchPlayer player = match.PlayerById(NetworkSession.PlayerIdOf(clientId));
            if (player == null || player.Hero == null)
                return;
            // Герой остаётся на карте и стоит на месте; игрок может переподключиться и получить его обратно.
            var controller = player.Hero.GetComponent<HeroController>();
            if (controller != null) controller.IssueStop();
            // С ботами на пустых местах героя вышедшего ведёт бот, пока игрок не вернётся.
            if (NetworkSession.FillWithBots)
            {
                BotBrain.Attach(player, MatchBots.ClosestLane(player.Hero.Position), NetworkSession.BotDifficulty);
                Debug.Log($"[Net] {player} вышел из игры, его героем пока играет бот.");
                return;
            }
            Debug.Log($"[Net] {player} вышел из игры, его герой ждёт на месте.");
        }

        private void OnCommand(ulong clientId, PlayerCommand command) => PlayerCommandExecutor.Execute(command);

        /// <summary>Сколько участников (людей и ботов) в команде.</summary>
        private int PlayersInTeam(TeamSide team)
        {
            int n = 0;
            foreach (MatchPlayer p in match.Players)
                if (p.Team == team) n++;
            return n;
        }

        /// <summary>Команда с меньшим числом людей; при равенстве — Dusk.</summary>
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
            Vector3 position = hero.transform.position;
            float yaw = hero.transform.eulerAngles.y;
            // Где сейчас вражеский герой в тумане, клиенту знать не положено: ставим его у своего фонтана.
            int team = ClientTeam(clientId);
            if (team >= 0 && !Relevant(team, hero))
            {
                Transform spawn = match.GetHeroSpawn(player.Team);
                if (spawn != null)
                {
                    position = spawn.position;
                    yaw = spawn.eulerAngles.y;
                }
            }
            using FastBufferWriter writer = NetProtocol.NewWriter(128);
            NetProtocol.Write(writer, new NetProtocol.HeroSpawn
            {
                PlayerId = player.Id,
                UnitId = hero.Id,
                Team = (byte)player.Team,
                IsYou = isYou,
                HeroName = player.HeroDefinition != null ? player.HeroDefinition.heroName : string.Empty,
                PlayerName = player.Name,
                Position = position,
                Yaw = yaw
            });
            NetworkSession.Instance.SendToClient(clientId, NetProtocol.Spawn, writer);
        }

        // ---------- События боя ----------

        private void Queue(in NetProtocol.GameEvent e, byte mask)
        {
            if (mask != 0 && NetworkSession.Instance != null && NetworkSession.Instance.ReadyClients.Count > 0)
                pendingEvents.Add(new PendingEvent { Event = e, Mask = mask });
        }

        /// <summary>Событие юнита — командам, которые его видят.</summary>
        private void QueueFor(Unit u, in NetProtocol.GameEvent e) => Queue(e, MaskOf(u));

        private void FlushEvents()
        {
            if (pendingEvents.Count == 0)
                return;
            for (int team = 0; team < TeamCount; team++)
            {
                if (teamClients[team].Count == 0)
                    continue;
                eventScratch.Clear();
                byte bit = (byte)(1 << team);
                for (int i = 0; i < pendingEvents.Count; i++)
                    if ((pendingEvents[i].Mask & bit) != 0)
                        eventScratch.Add(pendingEvents[i].Event);
                if (eventScratch.Count > 0)
                    SendEvents(teamClients[team], eventScratch);
            }
            pendingEvents.Clear();
        }

        private void OnCreepSpawned(Unit unit, bool melee, TeamSide side, bool mega)
        {
            if (unit == null) return;
            var e = new NetProtocol.GameEvent
            {
                Type = NetProtocol.EventType.UnitSpawn, Unit = unit.Id, Kind = (byte)NetProtocol.SpawnKind.LaneCreep,
                A = (byte)(melee ? 1 : 0), Team = (byte)side, Flag = mega,
                Point = unit.transform.position, F = unit.transform.eulerAngles.y
            };
            OnReplicableSpawned(unit, e);
        }

        private void OnNeutralSpawned(Unit unit, int campTypeIndex, int specIndex)
        {
            if (unit == null || campTypeIndex < 0 || campTypeIndex > byte.MaxValue || specIndex < 0 || specIndex > byte.MaxValue)
                return;
            var e = new NetProtocol.GameEvent
            {
                Type = NetProtocol.EventType.UnitSpawn, Unit = unit.Id, Kind = (byte)NetProtocol.SpawnKind.Neutral,
                A = (byte)campTypeIndex, B = (byte)specIndex, Team = (byte)TeamSide.Neutral,
                Point = unit.transform.position, F = unit.transform.eulerAngles.y
            };
            OnReplicableSpawned(unit, e);
        }

        /// <summary>Душа героя (Путь души) — как крип: своя команда знает сразу, враги — когда увидят.</summary>
        private void OnSoulAppeared(Unit hero, Unit soul)
        {
            if (hero == null || soul == null || soul.IsReplica)
                return;
            var e = new NetProtocol.GameEvent
            {
                Type = NetProtocol.EventType.UnitSpawn, Unit = soul.Id, Kind = (byte)NetProtocol.SpawnKind.Soul,
                Other = hero.Id, Team = (byte)hero.Team,
                Point = soul.transform.position, F = soul.transform.eulerAngles.y
            };
            OnReplicableSpawned(soul, e);
        }

        /// <summary>Душа дошла до святилища — своей команде и тем, кто видит святилище.</summary>
        private void OnShrineReached(Unit hero, Vector3 shrine, float saved, float remaining)
        {
            if (hero == null)
                return;
            byte mask = 0;
            FogOfWar fog = FogOfWar.Instance;
            for (int team = 0; team < TeamCount; team++)
                if (SideOf(team) == hero.Team || fog == null || fog.IsVisible(SideOf(team), shrine))
                    mask |= (byte)(1 << team);
            Queue(new NetProtocol.GameEvent
            {
                Type = NetProtocol.EventType.SoulShrine, Unit = hero.Id,
                Other = Mathf.RoundToInt(saved * 1000f), Point = shrine, F = remaining
            }, mask);
        }

        private void OnReplicableSpawned(Unit unit, in NetProtocol.GameEvent e)
        {
            spawnedUnits[unit.Id] = e;
            // Свои крипы команда знает сразу; чужих и нейтралов — когда увидит (UpdateKnowledge).
            byte mask = 0;
            for (int team = 0; team < TeamCount; team++)
            {
                if (!Sees(team, unit))
                    continue;
                known[team].Add(unit.Id);
                mask |= (byte)(1 << team);
            }
            Queue(e, mask);
        }

        private void OnUnitUnregistered(Unit unit)
        {
            if (unit == null)
                return;
            // Удаление живого крипа — тем, кто его знает (смерть клиент обработает сам: тело исчезнет по таймеру).
            if (spawnedUnits.Remove(unit.Id))
            {
                byte mask = 0;
                for (int team = 0; team < TeamCount; team++)
                    if (known[team].Remove(unit.Id))
                        mask |= (byte)(1 << team);
                Queue(new NetProtocol.GameEvent { Type = NetProtocol.EventType.Despawn, Unit = unit.Id }, mask);
            }
            for (int team = 0; team < TeamCount; team++)
            {
                sentHealth[team].Remove(unit.Id);
                lastSeen[team].Remove(unit.Id);
            }
            motors.Remove(unit);
        }

        private void OnUnitDied(Unit unit, Unit killer)
        {
            if (unit == null) return;
            var e = new NetProtocol.GameEvent
            {
                Type = NetProtocol.EventType.Died, Unit = unit.Id, Other = killer != null ? killer.Id : 0
            };
            if (spawnedUnits.Remove(unit.Id))
            {
                // Крип или нейтрал: смерть видят только те, кто его знает.
                byte mask = 0;
                for (int team = 0; team < TeamCount; team++)
                    if (known[team].Remove(unit.Id))
                        mask |= (byte)(1 << team);
                Queue(e, mask);
            }
            else
            {
                // Смерть героя и разрушение постройки — известны всем (счёт, таймер возрождения).
                Queue(e, AllTeams);
            }
        }

        private void OnUnitRevived(Unit unit)
        {
            if (unit != null)
                Queue(new NetProtocol.GameEvent { Type = NetProtocol.EventType.Revived, Unit = unit.Id }, AllTeams);
        }

        private void OnWindupStarted(UnitAttack attack, Unit target, float windup)
        {
            Unit unit = attack != null ? attack.GetComponent<Unit>() : null;
            if (unit == null || target == null) return;
            QueueFor(unit, new NetProtocol.GameEvent
            {
                Type = NetProtocol.EventType.AttackStart, Unit = unit.Id, Other = target.Id, F = windup
            });
        }

        private void OnWindupCancelled(UnitAttack attack)
        {
            Unit unit = attack != null ? attack.GetComponent<Unit>() : null;
            if (unit != null)
                QueueFor(unit, new NetProtocol.GameEvent { Type = NetProtocol.EventType.AttackCancel, Unit = unit.Id });
        }

        private void OnCastBegan(HeroController hero, int slot)
        {
            Unit unit = hero != null ? hero.GetComponent<Unit>() : null;
            if (unit == null || slot < 0 || slot > byte.MaxValue) return;
            QueueFor(unit, new NetProtocol.GameEvent { Type = NetProtocol.EventType.CastBegan, Unit = unit.Id, A = (byte)slot });
        }

        private void OnAbilityCommitted(HeroAbilities abilities, int slot, Unit target, Vector3 point)
        {
            Unit unit = abilities != null ? abilities.GetComponent<Unit>() : null;
            if (unit == null || slot < 0 || slot >= abilities.Count) return;
            QueueFor(unit, new NetProtocol.GameEvent
            {
                Type = NetProtocol.EventType.Cast, Unit = unit.Id, A = (byte)slot,
                B = (byte)Mathf.Clamp(abilities[slot].Level, 0, byte.MaxValue),
                Other = target != null ? target.Id : 0, Point = point
            });
        }

        private void OnTeleportStarted(HeroTeleport teleport)
        {
            Unit unit = teleport != null ? teleport.GetComponent<Unit>() : null;
            if (unit == null) return;
            QueueFor(unit, new NetProtocol.GameEvent
            {
                Type = NetProtocol.EventType.TeleportBegin, Unit = unit.Id, Point = teleport.Destination, F = teleport.ChannelTime
            });
        }

        // ---------- Эффекты на юнитах, золото, способности лесных крипов ----------

        private readonly Dictionary<GameObject, int> vfxIndex = new Dictionary<GameObject, int>();

        /// <summary>Номер эффекта = место в MatchConfig.vfxCatalog (+1; 0 — без эффекта). Список одинаковый у всех копий игры.</summary>
        private void BuildVfxIndex()
        {
            vfxIndex.Clear();
            GameObject[] catalog = match.Config != null ? match.Config.vfxCatalog : null;
            if (catalog == null)
                return;
            for (int i = 0; i < catalog.Length && i < ushort.MaxValue - 1; i++)
                if (catalog[i] != null && !vfxIndex.ContainsKey(catalog[i]))
                    vfxIndex[catalog[i]] = i + 1;
        }

        /// <summary>Хэш id эффекта (FNV-1a): одинаковый на сервере при наложении и снятии.</summary>
        internal static int StatusHash(string id)
        {
            unchecked
            {
                uint h = 2166136261;
                if (id != null)
                    foreach (char c in id) { h ^= c; h *= 16777619; }
                return (int)h;
            }
        }

        private void OnStatusApplied(Unit unit, ActiveStatus status)
        {
            if (unit == null || unit.Id == 0 || status == null || status.Data == null)
                return;
            StatusEffectData d = status.Data;
            int vfx = d.attachedVfx != null && vfxIndex.TryGetValue(d.attachedVfx, out int index) ? index : 0;
            QueueFor(unit, new NetProtocol.GameEvent
            {
                Type = NetProtocol.EventType.StatusApplied, Unit = unit.Id, Other = StatusHash(d.id),
                Kind = (byte)(vfx >> 8), A = (byte)(vfx & 0xFF), B = (byte)d.states, Flag = d.isDebuff,
                F = status.Remaining, Point = new Vector3(d.vfxHeight, d.moveSpeedPercent, 0f)
            });
        }

        private void OnStatusRemoved(Unit unit, StatusEffectData data)
        {
            // Снятие — всем, кто мог видеть наложение (иначе эффект провисит до конца срока).
            if (unit != null && unit.Id != 0 && data != null && unit.IsAlive)
                Queue(new NetProtocol.GameEvent
                {
                    Type = NetProtocol.EventType.StatusRemoved, Unit = unit.Id, Other = StatusHash(data.id)
                }, AllTeams);
        }

        /// <summary>«+N» над убитым: только команде героя (показывает его владелец).</summary>
        private void OnGoldGained(HeroProgression progression, int amount, Vector3? source)
        {
            Unit unit = progression != null ? progression.Unit : null;
            if (unit == null || !source.HasValue || amount <= 0 || IsHostHero(unit))
                return;
            int team = TeamIndex(unit.Team);
            if (team >= 0)
                Queue(new NetProtocol.GameEvent
                {
                    Type = NetProtocol.EventType.GoldAward, Unit = unit.Id, Point = source.Value, F = amount, Flag = false
                }, (byte)(1 << team));
        }

        /// <summary>Монеты к герою за добивание.</summary>
        private void OnGoldCoins(Unit receiver, Vector3 from, int amount)
        {
            if (receiver == null || amount <= 0 || IsHostHero(receiver))
                return;
            int team = TeamIndex(receiver.Team);
            if (team >= 0)
                Queue(new NetProtocol.GameEvent
                {
                    Type = NetProtocol.EventType.GoldAward, Unit = receiver.Id, Point = from, F = amount, Flag = true
                }, (byte)(1 << team));
        }

        private bool IsHostHero(Unit unit) => match.LocalHero == unit;

        private void OnNeutralVisual(Unit unit, int ability, NeutralAbilities.VisualStage stage, Unit target, Vector3 point)
        {
            if (unit == null || unit.Id == 0 || ability < 0 || ability > byte.MaxValue)
                return;
            var e = new NetProtocol.GameEvent
            {
                Type = NetProtocol.EventType.NeutralAbility, Unit = unit.Id, A = (byte)ability, B = (byte)stage,
                Other = target != null ? target.Id : 0, Point = point
            };
            // Взрыв при смерти виден там, где умер крип; остальное — тем, кто видит крипа.
            if (stage == NeutralAbilities.VisualStage.DeathBurst)
                Queue(e, AllTeamsSeeing(point));
            else
                QueueFor(unit, e);
        }

        /// <summary>Команды, которым видна точка (по туману сервера).</summary>
        private static byte AllTeamsSeeing(Vector3 point)
        {
            FogOfWar fog = FogOfWar.Instance;
            if (fog == null)
                return AllTeams;
            byte mask = 0;
            for (int team = 0; team < TeamCount; team++)
                if (fog.IsVisible(SideOf(team), point))
                    mask |= (byte)(1 << team);
            return mask;
        }

        private void OnTeleportArrived(HeroTeleport teleport) => QueueTeleportEnd(teleport, true);
        private void OnTeleportInterrupted(HeroTeleport teleport) => QueueTeleportEnd(teleport, false);

        private void QueueTeleportEnd(HeroTeleport teleport, bool arrived)
        {
            Unit unit = teleport != null ? teleport.GetComponent<Unit>() : null;
            // Конец канала — всем, кто мог видеть его начало (иначе у них останется висеть эффект).
            if (unit != null)
                Queue(new NetProtocol.GameEvent { Type = NetProtocol.EventType.TeleportEnd, Unit = unit.Id, Flag = arrived }, AllTeams);
        }

        // Next выбирается после события смены, поэтому состояние погоды отправляется в конце кадра.
        private void OnWeatherChanged(WeatherKind kind) => weatherDirty = true;

        private void OnWeatherWarning(WeatherKind next, float secondsLeft)
        {
            WeatherSystem weather = WeatherSystem.Instance;
            if (weather == null || weather.IsReplica) return;
            Queue(new NetProtocol.GameEvent
            {
                Type = NetProtocol.EventType.WeatherWarning, B = (byte)next, F = weather.NextChangeTime
            }, AllTeams);
        }

        private void OnLightningMarked(Vector3 point, float delay)
        {
            Queue(new NetProtocol.GameEvent { Type = NetProtocol.EventType.Lightning, Point = point, F = delay }, AllTeams);
        }

        private static bool TryMakeWeatherState(out NetProtocol.GameEvent e)
        {
            WeatherSystem weather = WeatherSystem.Instance;
            if (weather == null || weather.IsReplica)
            {
                e = default;
                return false;
            }
            e = new NetProtocol.GameEvent
            {
                Type = NetProtocol.EventType.WeatherState, A = (byte)weather.Current, B = (byte)weather.Next,
                F = weather.NextChangeTime
            };
            return true;
        }

        private static void SendEvents(IReadOnlyList<ulong> clients, List<NetProtocol.GameEvent> events)
        {
            NetworkSession session = NetworkSession.Instance;
            if (session == null || clients.Count == 0)
                return;
            int index = 0;
            while (index < events.Count)
            {
                using FastBufferWriter writer = NetProtocol.NewWriter(EventBytesPerMessage + 128, EventBytesPerMessage + 256);
                int countPos = writer.Position;
                writer.WriteValueSafe((ushort)0);
                ushort count = 0;
                while (index < events.Count && writer.Position < EventBytesPerMessage && count < ushort.MaxValue)
                {
                    NetProtocol.Write(writer, events[index]);
                    index++;
                    count++;
                }
                int end = writer.Position;
                writer.Seek(countPos);
                writer.WriteValueSafe(count);
                writer.Seek(end);
                session.SendToClients(clients, NetProtocol.Events, writer, NetworkDelivery.ReliableFragmentedSequenced);
            }
        }

        // ---------- Снимки мира ----------

        /// <summary>
        /// Снимок мира для клиентов одной команды, частями. В снимок попадают свои юниты и чужие, которые
        /// команда видит (туман войны считает сервер). refreshStatic — включить и постройки без изменений;
        /// broadcast — снимок для всей команды (запоминаем отправленное здоровье), иначе — одному новому клиенту.
        /// </summary>
        private void SendSnapshot(IReadOnlyList<ulong> clients, int team, bool refreshStatic, bool broadcast)
        {
            NetworkSession session = NetworkSession.Instance;
            if (session == null || clients.Count == 0)
                return;

            Dictionary<int, float> healthCache = sentHealth[team];
            stateBuffer.Clear();
            IReadOnlyList<Unit> all = UnitRegistry.All;
            for (int i = 0; i < all.Count; i++)
            {
                Unit u = all[i];
                if (u == null || u.Id == 0)
                    continue;
                // Крипы и нейтралы — только те, о которых команде сообщено; остальные — пока видны.
                bool include = spawnedUnits.ContainsKey(u.Id) ? known[team].Contains(u.Id) : Relevant(team, u);
                if (!include)
                    continue;
                if (!motors.TryGetValue(u, out UnitMotor motor))
                    motors[u] = motor = u.GetComponent<UnitMotor>();
                bool moves = motor != null;
                // Неподвижные (постройки) — только при изменении здоровья или раз в StaticRefresh.
                if (!moves && !refreshStatic && healthCache.TryGetValue(u.Id, out float last) && Mathf.Approximately(last, u.Health))
                    continue;
                if (broadcast)
                    healthCache[u.Id] = u.Health;

                var flags = NetProtocol.StateFlags.None;
                if (u.IsAlive) flags |= NetProtocol.StateFlags.Alive;
                var s = new NetProtocol.UnitState
                {
                    UnitId = u.Id, Health = u.Health, MaxHealth = u.MaxHealth
                };
                if (moves)
                {
                    flags |= NetProtocol.StateFlags.Motion;
                    Vector3 v = motor.Velocity;
                    s.Position = u.transform.position;
                    s.Yaw = u.transform.eulerAngles.y;
                    s.FlatVelocity = new Vector2(v.x, v.z);
                }
                if (u.MaxMana > 0f)
                {
                    flags |= NetProtocol.StateFlags.Mana;
                    s.Mana = u.Mana;
                    s.MaxMana = u.MaxMana;
                }
                s.Flags = flags;
                stateBuffer.Add(s);
            }

            float now = Time.unscaledTime;
            float matchTime = match.MatchTime;
            int index = 0;
            do
            {
                int count = Mathf.Min(NetProtocol.SnapshotUnitsPerMessage, stateBuffer.Count - index);
                int size = 4 + 4 + 1 + count * NetProtocol.SnapshotEntryMaxSize;
                using FastBufferWriter writer = NetProtocol.NewWriter(size, size);
                writer.WriteValueSafe(now);
                writer.WriteValueSafe(matchTime);
                writer.WriteValueSafe((byte)count);
                for (int i = 0; i < count; i++)
                    NetProtocol.Write(writer, stateBuffer[index + i]);
                index += count;
                // Снимок устаревает быстро: потерянный не переотправляется.
                session.SendToClients(clients, NetProtocol.Snapshot, writer, NetworkDelivery.UnreliableSequenced);
            }
            while (index < stateBuffer.Count);
        }

        // ---------- Состояние героев ----------

        private void SendHeroStates(ulong clientId)
        {
            NetworkSession session = NetworkSession.Instance;
            if (session == null)
                return;
            int ownerId = NetworkSession.PlayerIdOf(clientId);

            int count = 0;
            foreach (MatchPlayer p in match.Players)
                if (p.Hero != null) count++;
            if (count == 0)
                return;

            using FastBufferWriter writer = NetProtocol.NewWriter(512, 16 * 1024);
            writer.WriteValueSafe((byte)Mathf.Min(count, byte.MaxValue));
            int written = 0;
            foreach (MatchPlayer p in match.Players)
            {
                if (p.Hero == null || written >= byte.MaxValue)
                    continue;
                FillHeroState(p.Hero, p.Id == ownerId, heroState);
                NetProtocol.Write(writer, heroState);
                written++;
            }
            session.SendToClient(clientId, NetProtocol.HeroStates, writer, NetworkDelivery.ReliableFragmentedSequenced);
        }

        private static void FillHeroState(Unit unit, bool owner, NetProtocol.HeroState s)
        {
            s.UnitId = unit.Id;
            var hero = unit.GetComponent<Hero>();
            HeroProgression progression = hero != null ? hero.Progression : null;
            s.Level = (byte)Mathf.Clamp(progression != null ? progression.Level : 1, 1, byte.MaxValue);
            s.Xp = progression != null ? progression.Xp : 0f;
            s.Gold = owner && progression != null ? progression.Gold : -1;
            s.SkillPoints = (byte)Mathf.Clamp(progression != null ? progression.SkillPoints : 0, 0, byte.MaxValue);

            var abilities = unit.GetComponent<HeroAbilities>();
            for (int i = 0; i < NetProtocol.AbilitySlots; i++)
            {
                AbilitySlot slot = abilities != null && i < abilities.Count ? abilities[i] : null;
                s.AbilityLevels[i] = (byte)Mathf.Clamp(slot != null ? slot.Level : 0, 0, byte.MaxValue);
                s.CooldownRemaining[i] = slot != null ? slot.CooldownRemaining : 0f;
                s.CooldownTotal[i] = slot != null ? slot.CooldownTotal : 0f;
            }

            HeroInventory inventory = hero != null ? hero.Inventory : null;
            for (int i = 0; i < NetProtocol.ItemSlots; i++)
            {
                InventorySlot slot = inventory != null && i < HeroInventory.SlotCount ? inventory[i] : null;
                s.Items[i] = slot != null && slot.Item != null ? slot.Item.id : string.Empty;
                s.Charges[i] = slot != null && slot.Item != null ? slot.Charges : 0;
            }

            var teleport = unit.GetComponent<HeroTeleport>();
            s.TeleportCharges = (byte)Mathf.Clamp(teleport != null ? teleport.Charges : 0, 0, byte.MaxValue);
            s.TeleportCooldown = teleport != null ? teleport.CooldownRemaining : 0f;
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
            if (!NetworkSession.TryGetClientId(player.Id, out ulong clientId))
                return; // игрок вышел из игры
            using FastBufferWriter writer = NetProtocol.NewWriter(64);
            writer.WriteValueSafe(text);
            NetworkSession.Instance.SendToClient(clientId, NetProtocol.Error, writer);
        }

        // =====================================================================
        // Клиент
        // =====================================================================

        private readonly Dictionary<int, NetUnitReplica> replicas = new Dictionary<int, NetUnitReplica>(256);
        /// <summary>С какого момента снимки расходятся с событиями о жизни юнита.</summary>
        private readonly Dictionary<int, float> aliveMismatch = new Dictionary<int, float>();
        private Transform replicaRoot;
        /// <summary>Клиент: способности копий лесных крипов (для визуала по событиям сервера).</summary>
        private readonly Dictionary<int, NeutralAbility[]> neutralAbilities = new Dictionary<int, NeutralAbility[]>();
        /// <summary>Клиент: подсветка замаха лесного крипа и когда её убрать, если удар не пришёл (замах сбит).</summary>
        private readonly Dictionary<int, (GameObject vfx, float until)> telegraphs = new Dictionary<int, (GameObject, float)>();
        private readonly List<int> telegraphScratch = new List<int>(8);
        /// <summary>Клиент: эффекты, наложенные сервером (по хэшу id), — данные для копий.</summary>
        private readonly Dictionary<int, StatusEffectData> remoteStatuses = new Dictionary<int, StatusEffectData>();

        // Часы клиента: разница между своим временем и временем сервера (минимальная задержка).
        private float clockOffset;
        private bool hasClock;

        /// <summary>Клиент: оценка текущего времени сервера (Time.unscaledTime сервера).</summary>
        public float ServerNow => Time.unscaledTime - clockOffset;

        private float rtt = 0.1f;
        private float nextRttSample;
        /// <summary>Клиент: время туда-обратно до сервера, секунды (для предсказания своего героя).</summary>
        public float RoundTripTime => rtt;
        /// <summary>Клиент: копия своего героя (ей отдаются приказы для предсказания движения).</summary>
        private NetUnitReplica localReplica;

        private void SampleRoundTrip()
        {
            if (Time.unscaledTime < nextRttSample)
                return;
            nextRttSample = Time.unscaledTime + 0.5f;
            NetworkSession session = NetworkSession.Instance;
            var transport = session != null && session.Manager != null ? session.Manager.NetworkConfig.NetworkTransport : null;
            if (transport == null)
                return;
            ulong ms = transport.GetCurrentRtt(NetworkManager.ServerClientId);
            // Оценка транспорта бывает сильно завышена (подтверждения идут с задержкой) — для предсказания
            // хватает разумных пределов: больше 0.3 с вперёд угадывать всё равно нельзя.
            if (ms > 0)
                rtt = Mathf.Lerp(rtt, Mathf.Clamp(ms / 1000f, 0.03f, 0.3f), 0.5f);
        }

        /// <summary>Свой приказ: «идти» — герой трогается сразу; остальные — ждём сервер.</summary>
        private void OnCommandSent(PlayerCommand command)
        {
            if (localReplica == null)
                return;
            // Герой мёртв — приказы идут его душе (Путь души), её ведёт сервер без предсказания.
            if (localReplica.TryGetComponent(out Unit own) && !own.IsAlive)
                return;
            switch (command.Type)
            {
                case PlayerCommandType.Move:
                    localReplica.PredictMove(command.Point);
                    break;
                case PlayerCommandType.Stop:
                case PlayerCommandType.Hold:
                    localReplica.ClearPrediction(true);
                    break;
                case PlayerCommandType.Attack:
                case PlayerCommandType.AttackMove:
                case PlayerCommandType.Cast:
                case PlayerCommandType.Teleport:
                    localReplica.ClearPrediction(false);
                    break;
            }
        }

        private void StartClient()
        {
            NetworkSession.SpawnReceived += OnSpawn;
            NetworkSession.SnapshotReceived += OnSnapshot;
            NetworkSession.EventsReceived += OnEvents;
            NetworkSession.HeroStatesReceived += OnHeroStates;
            NetworkSession.ErrorReceived += OnServerError;
            NetworkSession.Disconnected += OnDisconnected;
            UnitRegistry.Unregistered += OnReplicaUnregistered;
            PlayerCommands.Sent += OnCommandSent;
            PlayerCommands.Channel = new NetworkCommandChannel();

            using FastBufferWriter writer = NetProtocol.NewWriter(8);
            NetworkSession.Instance.SendToServer(NetProtocol.Ready, writer);
        }

        private void StopClient()
        {
            NetworkSession.SpawnReceived -= OnSpawn;
            NetworkSession.SnapshotReceived -= OnSnapshot;
            NetworkSession.EventsReceived -= OnEvents;
            NetworkSession.HeroStatesReceived -= OnHeroStates;
            NetworkSession.ErrorReceived -= OnServerError;
            NetworkSession.Disconnected -= OnDisconnected;
            UnitRegistry.Unregistered -= OnReplicaUnregistered;
            PlayerCommands.Sent -= OnCommandSent;
            PlayerCommands.Channel = null;
        }

        private void OnReplicaUnregistered(Unit unit)
        {
            if (unit == null) return;
            replicas.Remove(unit.Id);
            aliveMismatch.Remove(unit.Id);
            neutralAbilities.Remove(unit.Id);
            ReleaseTelegraph(unit.Id);
        }

        private void ReleaseTelegraph(int unitId)
        {
            if (telegraphs.TryGetValue(unitId, out var t))
            {
                if (t.vfx != null) VfxPool.Release(t.vfx);
                telegraphs.Remove(unitId);
            }
        }

        /// <summary>Клиент: убрать подсветки замахов, удар которых так и не пришёл (крипа оглушили).</summary>
        private void ExpireTelegraphs()
        {
            if (telegraphs.Count == 0)
                return;
            telegraphScratch.Clear();
            foreach (var pair in telegraphs)
                if (Time.time >= pair.Value.until)
                    telegraphScratch.Add(pair.Key);
            foreach (int id in telegraphScratch)
                ReleaseTelegraph(id);
        }

        private StatusEffectData RemoteStatus(in NetProtocol.GameEvent e)
        {
            if (!remoteStatuses.TryGetValue(e.Other, out StatusEffectData data))
            {
                data = new StatusEffectData { id = "net_" + e.Other.ToString("x8") };
                remoteStatuses[e.Other] = data;
            }
            int vfx = (e.Kind << 8) | e.A;
            GameObject[] catalog = match.Config != null ? match.Config.vfxCatalog : null;
            data.attachedVfx = vfx > 0 && catalog != null && vfx - 1 < catalog.Length ? catalog[vfx - 1] : null;
            data.duration = Mathf.Max(0.05f, e.F);
            data.isDebuff = e.Flag;
            data.states = (UnitStates)e.B;
            data.vfxHeight = e.Point.x;
            data.moveSpeedPercent = e.Point.y;
            return data;
        }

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
            TrackReplica(hero, s.Position, s.Yaw);
            if (s.IsYou && hero.TryGetComponent(out NetUnitReplica own) && !NoPrediction)
            {
                own.Predict = true;
                localReplica = own;
            }
            Debug.Log($"[Net] Появился герой {hero.name}{(s.IsYou ? " (ваш)" : "")}.");
        }

        private void TrackReplica(Unit unit, Vector3 position, float yaw)
        {
            var replica = unit.GetComponent<NetUnitReplica>();
            if (replica == null)
                return;
            replica.Push(hasClock ? ServerNow : 0f, position, yaw, Vector2.zero, snap: true);
            replicas[unit.Id] = replica;
        }

        private void OnSnapshot(float serverTime, float matchTime, List<NetProtocol.UnitState> states)
        {
            float sample = Time.unscaledTime - serverTime;
            // Минимум задержки + медленный дрейф вверх, чтобы пережить рост пинга.
            clockOffset = hasClock ? Mathf.Min(sample, clockOffset + 0.002f) : sample;
            hasClock = true;
            match.SyncMatchTime(matchTime);

            for (int i = 0; i < states.Count; i++)
            {
                NetProtocol.UnitState st = states[i];
                Unit unit = UnitRegistry.Find(st.UnitId);
                if (unit == null || !unit.IsReplica)
                    continue;

                unit.SetNetworkVitals(st.Health, st.MaxHealth, st.Mana, st.MaxMana);
                if (st.HasMotion && replicas.TryGetValue(st.UnitId, out NetUnitReplica replica) && replica != null)
                    replica.Push(serverTime, st.Position, st.Yaw, st.FlatVelocity, snap: false);
                CheckAlive(unit, st.Alive);
            }
        }

        /// <summary>
        /// Смерть и возрождение приходят событиями; снимок — запасной путь (подключение посреди матча,
        /// разрушенные постройки), если расхождение держится дольше AliveMismatchTolerance.
        /// </summary>
        private void CheckAlive(Unit unit, bool alive)
        {
            if (unit.IsAlive == alive)
            {
                aliveMismatch.Remove(unit.Id);
                return;
            }
            float now = Time.unscaledTime;
            if (!aliveMismatch.TryGetValue(unit.Id, out float since))
            {
                aliveMismatch[unit.Id] = now;
                return;
            }
            if (now - since < AliveMismatchTolerance)
                return;
            aliveMismatch.Remove(unit.Id);
            if (alive) unit.ApplyNetworkRevive();
            else unit.ApplyNetworkDeath(null);
        }

        private void OnEvents(List<NetProtocol.GameEvent> events)
        {
            for (int i = 0; i < events.Count; i++)
            {
                try
                {
                    ApplyEvent(events[i]);
                }
                catch (Exception e)
                {
                    Debug.LogException(e);
                }
            }
        }

        private void ApplyEvent(in NetProtocol.GameEvent e)
        {
            switch (e.Type)
            {
                case NetProtocol.EventType.UnitSpawn:
                    SpawnReplica(e);
                    break;
                case NetProtocol.EventType.StatusApplied:
                {
                    Unit u = UnitRegistry.Find(e.Unit);
                    if (u != null && u.IsReplica && u.IsAlive)
                    {
                        StatusEffectData data = RemoteStatus(e);
                        u.AddStatus(data, null, data.duration);
                    }
                    break;
                }
                case NetProtocol.EventType.StatusRemoved:
                {
                    Unit u = UnitRegistry.Find(e.Unit);
                    if (u != null && u.IsReplica)
                        u.RemoveStatus("net_" + e.Other.ToString("x8"));
                    break;
                }
                case NetProtocol.EventType.GoldAward:
                {
                    Unit u = UnitRegistry.Find(e.Unit);
                    if (u == null || u != match.LocalHero)
                        break;
                    int amount = Mathf.RoundToInt(e.F);
                    if (e.Flag)
                        GoldDrop.PlayAt(e.Point, u, amount);
                    else if (u.TryGetComponent(out HeroProgression progression))
                        progression.ShowRemoteGold(amount, e.Point);
                    break;
                }
                case NetProtocol.EventType.NeutralAbility:
                {
                    if (!neutralAbilities.TryGetValue(e.Unit, out NeutralAbility[] list) || e.A >= list.Length)
                        break;
                    Unit u = UnitRegistry.Find(e.Unit);
                    if (u == null)
                        break;
                    NeutralAbility a = list[e.A];
                    var stage = (NeutralAbilities.VisualStage)e.B;
                    if (stage != NeutralAbilities.VisualStage.StrikeHit)
                        ReleaseTelegraph(e.Unit);
                    GameObject telegraph = NeutralAbilities.PlayVisual(u, a, stage, UnitRegistry.Find(e.Other), e.Point);
                    if (telegraph != null)
                        telegraphs[e.Unit] = (telegraph, Time.time + a.castTime + 0.4f);
                    break;
                }
                case NetProtocol.EventType.Despawn:
                {
                    Unit u = UnitRegistry.Find(e.Unit);
                    if (u != null && u.IsReplica && !u.IsStructure)
                    {
                        // Герой бота, уступившего место человеку: участник уходит из матча вместе с героем.
                        if (u.IsHero)
                            match.RemovePlayer(match.PlayerOf(u));
                        Destroy(u.gameObject);
                    }
                    break;
                }
                case NetProtocol.EventType.Died:
                {
                    Unit u = UnitRegistry.Find(e.Unit);
                    if (u != null)
                    {
                        aliveMismatch.Remove(u.Id);
                        u.ApplyNetworkDeath(UnitRegistry.Find(e.Other));
                    }
                    break;
                }
                case NetProtocol.EventType.Revived:
                {
                    Unit u = UnitRegistry.Find(e.Unit);
                    if (u != null)
                    {
                        aliveMismatch.Remove(u.Id);
                        u.ApplyNetworkRevive();
                    }
                    break;
                }
                case NetProtocol.EventType.AttackStart:
                {
                    Unit u = UnitRegistry.Find(e.Unit);
                    Unit target = UnitRegistry.Find(e.Other);
                    var attack = u != null && u.IsReplica ? u.GetComponent<UnitAttack>() : null;
                    if (attack != null && target != null)
                        attack.PlayRemoteWindup(target, e.F);
                    break;
                }
                case NetProtocol.EventType.AttackCancel:
                {
                    Unit u = UnitRegistry.Find(e.Unit);
                    var attack = u != null && u.IsReplica ? u.GetComponent<UnitAttack>() : null;
                    if (attack != null) attack.Cancel();
                    break;
                }
                case NetProtocol.EventType.CastBegan:
                {
                    Unit u = UnitRegistry.Find(e.Unit);
                    var abilities = u != null && u.IsReplica ? u.GetComponent<HeroAbilities>() : null;
                    if (abilities == null || e.A >= abilities.Count) break;
                    AbilityDefinition def = abilities[e.A].Definition;
                    var animator = u.GetComponent<UnitAnimator>();
                    if (def != null && animator != null)
                        animator.PlayCast(def.castPoint, def.castAnimation);
                    break;
                }
                case NetProtocol.EventType.Cast:
                {
                    Unit u = UnitRegistry.Find(e.Unit);
                    var abilities = u != null && u.IsReplica ? u.GetComponent<HeroAbilities>() : null;
                    if (abilities != null)
                        abilities.PlayRemoteCast(e.A, e.B, UnitRegistry.Find(e.Other), e.Point);
                    break;
                }
                case NetProtocol.EventType.TeleportBegin:
                {
                    Unit u = UnitRegistry.Find(e.Unit);
                    var teleport = u != null && u.IsReplica ? u.GetComponent<HeroTeleport>() : null;
                    if (teleport != null) teleport.PlayRemoteBegin(e.Point, e.F);
                    break;
                }
                case NetProtocol.EventType.TeleportEnd:
                {
                    Unit u = UnitRegistry.Find(e.Unit);
                    var teleport = u != null && u.IsReplica ? u.GetComponent<HeroTeleport>() : null;
                    if (teleport != null) teleport.PlayRemoteEnd(e.Flag);
                    break;
                }
                case NetProtocol.EventType.WeatherState:
                {
                    WeatherSystem weather = WeatherSystem.Instance;
                    if (weather != null) weather.ApplyRemoteState((WeatherKind)e.A, (WeatherKind)e.B, e.F);
                    break;
                }
                case NetProtocol.EventType.WeatherWarning:
                {
                    WeatherSystem weather = WeatherSystem.Instance;
                    if (weather != null) weather.ApplyRemoteWarning((WeatherKind)e.B, e.F);
                    break;
                }
                case NetProtocol.EventType.Lightning:
                {
                    WeatherSystem weather = WeatherSystem.Instance;
                    if (weather != null) weather.PlayRemoteLightning(e.Point, e.F);
                    break;
                }
                case NetProtocol.EventType.SoulShrine:
                    SoulPath.ApplyRemoteShrine(UnitRegistry.Find(e.Unit), e.Point, e.Other / 1000f, e.F);
                    break;
            }
        }

        private void SpawnReplica(in NetProtocol.GameEvent e)
        {
            if (UnitRegistry.Find(e.Unit) != null)
                return;
            MatchConfig config = match.Config;
            if (config == null)
                return;
            if (replicaRoot == null)
                replicaRoot = new GameObject("--- Net Units ---").transform;

            Quaternion rotation = Quaternion.Euler(0f, e.F, 0f);
            Unit unit = null;
            switch ((NetProtocol.SpawnKind)e.Kind)
            {
                case NetProtocol.SpawnKind.LaneCreep:
                {
                    CreepDefinition def = e.A == 1 ? config.meleeCreep : config.rangedCreep;
                    unit = CreepWaveSpawner.CreateCreep(config, def, (TeamSide)e.Team, e.Flag, e.Point, rotation, replicaRoot);
                    break;
                }
                case NetProtocol.SpawnKind.Neutral:
                {
                    NeutralCampType[] types = config.neutrals != null ? config.neutrals.campTypes : null;
                    if (types == null || e.A >= types.Length || types[e.A] == null) break;
                    NeutralCreepSpec[] specs = types[e.A].creeps;
                    if (specs == null || e.B >= specs.Length) break;
                    unit = NeutralCampManager.CreateNeutral(config, specs[e.B], e.Point, rotation, replicaRoot);
                    if (unit != null && specs[e.B].abilities != null && specs[e.B].abilities.Length > 0)
                        neutralAbilities[e.Unit] = specs[e.B].abilities;
                    break;
                }
                case NetProtocol.SpawnKind.Soul:
                    unit = SoulPath.CreateSoul(config.soulPath, UnitRegistry.Find(e.Other), e.Point, replicaRoot, config.unitDeathVfx);
                    if (unit != null) unit.transform.rotation = rotation;
                    break;
            }
            if (unit == null)
            {
                Debug.LogWarning($"[Net] Не удалось создать копию юнита {e.Unit} (вид {e.Kind}).");
                return;
            }

            MatchBootstrap.MakeUnitReplica(unit);
            UnitRegistry.Reassign(unit, e.Unit);
            TrackReplica(unit, e.Point, e.F);
        }

        private void OnHeroStates(List<NetProtocol.HeroState> states)
        {
            for (int i = 0; i < states.Count; i++)
            {
                NetProtocol.HeroState s = states[i];
                Unit unit = UnitRegistry.Find(s.UnitId);
                if (unit == null || !unit.IsReplica)
                    continue;
                var hero = unit.GetComponent<Hero>();
                if (hero == null)
                    continue;

                // Сначала способности: событие Changed прогрессии обновит HUD уже с ними.
                var abilities = unit.GetComponent<HeroAbilities>();
                if (abilities != null)
                {
                    for (int a = 0; a < NetProtocol.AbilitySlots && a < abilities.Count; a++)
                    {
                        AbilitySlot slot = abilities[a];
                        if (slot.Definition == null) continue;
                        slot.Level = Mathf.Clamp(s.AbilityLevels[a], 0, slot.Definition.maxLevel);
                        slot.SetCooldown(s.CooldownRemaining[a], s.CooldownTotal[a]);
                    }
                }
                if (hero.Inventory != null)
                    hero.Inventory.ApplyNetworkSlots(s.Items, s.Charges);
                if (hero.Progression != null)
                    hero.Progression.ApplyNetworkState(s.Level, s.Xp, s.Gold, s.SkillPoints);
                var teleport = unit.GetComponent<HeroTeleport>();
                if (teleport != null)
                    teleport.ApplyNetworkState(s.TeleportCharges, s.TeleportCooldown);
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
