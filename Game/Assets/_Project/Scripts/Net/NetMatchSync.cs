using System;
using System.Collections.Generic;
using LastStand.Abilities;
using LastStand.Controls;
using LastStand.Core;
using LastStand.Creeps;
using LastStand.Economy;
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
        }

        // =====================================================================
        // Сервер
        // =====================================================================

        private readonly List<ulong> sendList = new List<ulong>(8);
        private readonly Dictionary<HeroController, Action<string>> errorHooks = new Dictionary<HeroController, Action<string>>();
        private readonly List<NetProtocol.GameEvent> pendingEvents = new List<NetProtocol.GameEvent>(64);
        /// <summary>Живые крипы и нейтралы: как их создать (для тех, кто подключится позже).</summary>
        private readonly Dictionary<int, NetProtocol.GameEvent> spawnedUnits = new Dictionary<int, NetProtocol.GameEvent>(128);
        private readonly Dictionary<int, float> sentHealth = new Dictionary<int, float>(256);
        private readonly Dictionary<Unit, UnitMotor> motors = new Dictionary<Unit, UnitMotor>(256);
        private readonly List<NetProtocol.UnitState> stateBuffer = new List<NetProtocol.UnitState>(256);
        private readonly NetProtocol.HeroState heroState = new NetProtocol.HeroState();
        private float nextSnapshot;
        private float nextStaticRefresh;
        private float nextHeroStates;
        private float nextWeatherRefresh;
        private bool weatherDirty;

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

            if (weatherDirty || Time.unscaledTime >= nextWeatherRefresh)
            {
                weatherDirty = false;
                nextWeatherRefresh = Time.unscaledTime + WeatherRefresh;
                if (TryMakeWeatherState(out NetProtocol.GameEvent weather))
                    pendingEvents.Add(weather);
            }

            // События — каждый кадр (порядок важен: появление крипа раньше его первой атаки).
            if (pendingEvents.Count > 0)
            {
                if (sendList.Count > 0)
                    SendEvents(sendList, pendingEvents);
                pendingEvents.Clear();
            }

            if (sendList.Count == 0)
                return;

            if (Time.unscaledTime >= nextSnapshot)
            {
                nextSnapshot = Time.unscaledTime + 1f / SnapshotRate;
                bool refreshStatic = Time.unscaledTime >= nextStaticRefresh;
                if (refreshStatic)
                    nextStaticRefresh = Time.unscaledTime + StaticRefresh;
                SendSnapshot(sendList, refreshStatic);
            }

            if (Time.unscaledTime >= nextHeroStates)
            {
                nextHeroStates = Time.unscaledTime + 1f / HeroStateRate;
                foreach (ulong clientId in sendList)
                    SendHeroStates(clientId);
            }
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

            // Мир на момент подключения: крипы, нейтралы, погода. Смерти построек и героев клиент
            // увидит по первым снимкам.
            var world = new List<NetProtocol.GameEvent>(spawnedUnits.Count + 1);
            foreach (var pair in spawnedUnits)
            {
                Unit u = UnitRegistry.Find(pair.Key);
                if (u == null || !u.IsAlive)
                    continue;
                NetProtocol.GameEvent e = pair.Value;
                e.Point = u.transform.position;
                e.F = u.transform.eulerAngles.y;
                world.Add(e);
            }
            if (TryMakeWeatherState(out NetProtocol.GameEvent weather))
                world.Add(weather);
            var single = new List<ulong>(1) { clientId };
            if (world.Count > 0)
                SendEvents(single, world);
            SendSnapshot(single, refreshStatic: true, broadcast: false);
            SendHeroStates(clientId);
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

        // ---------- События боя ----------

        private void Queue(in NetProtocol.GameEvent e)
        {
            if (NetworkSession.Instance != null && NetworkSession.Instance.ReadyClients.Count > 0)
                pendingEvents.Add(e);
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
            spawnedUnits[unit.Id] = e;
            Queue(e);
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
            spawnedUnits[unit.Id] = e;
            Queue(e);
        }

        private void OnUnitUnregistered(Unit unit)
        {
            // Удаление живого крипа (смерть клиент обработает сам: тело исчезнет по своему таймеру).
            if (unit != null && spawnedUnits.Remove(unit.Id))
                Queue(new NetProtocol.GameEvent { Type = NetProtocol.EventType.Despawn, Unit = unit.Id });
            if (unit != null)
            {
                sentHealth.Remove(unit.Id);
                motors.Remove(unit);
            }
        }

        private void OnUnitDied(Unit unit, Unit killer)
        {
            if (unit == null) return;
            spawnedUnits.Remove(unit.Id);
            Queue(new NetProtocol.GameEvent
            {
                Type = NetProtocol.EventType.Died, Unit = unit.Id, Other = killer != null ? killer.Id : 0
            });
        }

        private void OnUnitRevived(Unit unit)
        {
            if (unit != null)
                Queue(new NetProtocol.GameEvent { Type = NetProtocol.EventType.Revived, Unit = unit.Id });
        }

        private void OnWindupStarted(UnitAttack attack, Unit target, float windup)
        {
            Unit unit = attack != null ? attack.GetComponent<Unit>() : null;
            if (unit == null || target == null) return;
            Queue(new NetProtocol.GameEvent
            {
                Type = NetProtocol.EventType.AttackStart, Unit = unit.Id, Other = target.Id, F = windup
            });
        }

        private void OnWindupCancelled(UnitAttack attack)
        {
            Unit unit = attack != null ? attack.GetComponent<Unit>() : null;
            if (unit != null)
                Queue(new NetProtocol.GameEvent { Type = NetProtocol.EventType.AttackCancel, Unit = unit.Id });
        }

        private void OnCastBegan(HeroController hero, int slot)
        {
            Unit unit = hero != null ? hero.GetComponent<Unit>() : null;
            if (unit == null || slot < 0 || slot > byte.MaxValue) return;
            Queue(new NetProtocol.GameEvent { Type = NetProtocol.EventType.CastBegan, Unit = unit.Id, A = (byte)slot });
        }

        private void OnAbilityCommitted(HeroAbilities abilities, int slot, Unit target, Vector3 point)
        {
            Unit unit = abilities != null ? abilities.GetComponent<Unit>() : null;
            if (unit == null || slot < 0 || slot >= abilities.Count) return;
            Queue(new NetProtocol.GameEvent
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
            Queue(new NetProtocol.GameEvent
            {
                Type = NetProtocol.EventType.TeleportBegin, Unit = unit.Id, Point = teleport.Destination, F = teleport.ChannelTime
            });
        }

        private void OnTeleportArrived(HeroTeleport teleport) => QueueTeleportEnd(teleport, true);
        private void OnTeleportInterrupted(HeroTeleport teleport) => QueueTeleportEnd(teleport, false);

        private void QueueTeleportEnd(HeroTeleport teleport, bool arrived)
        {
            Unit unit = teleport != null ? teleport.GetComponent<Unit>() : null;
            if (unit != null)
                Queue(new NetProtocol.GameEvent { Type = NetProtocol.EventType.TeleportEnd, Unit = unit.Id, Flag = arrived });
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
            });
        }

        private void OnLightningMarked(Vector3 point, float delay)
        {
            Queue(new NetProtocol.GameEvent { Type = NetProtocol.EventType.Lightning, Point = point, F = delay });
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
        /// Снимок мира частями. refreshStatic — включить и неподвижные юниты без изменений;
        /// broadcast — снимок для всех (запоминаем отправленное здоровье построек), иначе — одному новому клиенту.
        /// </summary>
        private void SendSnapshot(IReadOnlyList<ulong> clients, bool refreshStatic, bool broadcast = true)
        {
            NetworkSession session = NetworkSession.Instance;
            if (session == null || clients.Count == 0)
                return;

            stateBuffer.Clear();
            IReadOnlyList<Unit> all = UnitRegistry.All;
            for (int i = 0; i < all.Count; i++)
            {
                Unit u = all[i];
                if (u == null || u.Id == 0)
                    continue;
                if (!motors.TryGetValue(u, out UnitMotor motor))
                    motors[u] = motor = u.GetComponent<UnitMotor>();
                bool moves = motor != null;
                // Неподвижные (постройки) — только при изменении здоровья или раз в StaticRefresh.
                if (!moves && !refreshStatic && sentHealth.TryGetValue(u.Id, out float last) && Mathf.Approximately(last, u.Health))
                    continue;
                if (broadcast)
                    sentHealth[u.Id] = u.Health;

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
            using FastBufferWriter writer = NetProtocol.NewWriter(64);
            writer.WriteValueSafe(text);
            NetworkSession.Instance.SendToClient(NetworkSession.ClientIdOf(player.Id), NetProtocol.Error, writer);
        }

        // =====================================================================
        // Клиент
        // =====================================================================

        private readonly Dictionary<int, NetUnitReplica> replicas = new Dictionary<int, NetUnitReplica>(256);
        /// <summary>С какого момента снимки расходятся с событиями о жизни юнита.</summary>
        private readonly Dictionary<int, float> aliveMismatch = new Dictionary<int, float>();
        private Transform replicaRoot;

        // Часы клиента: разница между своим временем и временем сервера (минимальная задержка).
        private float clockOffset;
        private bool hasClock;

        /// <summary>Клиент: оценка текущего времени сервера (Time.unscaledTime сервера).</summary>
        public float ServerNow => Time.unscaledTime - clockOffset;

        private void StartClient()
        {
            NetworkSession.SpawnReceived += OnSpawn;
            NetworkSession.SnapshotReceived += OnSnapshot;
            NetworkSession.EventsReceived += OnEvents;
            NetworkSession.HeroStatesReceived += OnHeroStates;
            NetworkSession.ErrorReceived += OnServerError;
            NetworkSession.Disconnected += OnDisconnected;
            UnitRegistry.Unregistered += OnReplicaUnregistered;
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
            PlayerCommands.Channel = null;
        }

        private void OnReplicaUnregistered(Unit unit)
        {
            if (unit == null) return;
            replicas.Remove(unit.Id);
            aliveMismatch.Remove(unit.Id);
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
                case NetProtocol.EventType.Despawn:
                {
                    Unit u = UnitRegistry.Find(e.Unit);
                    if (u != null && u.IsReplica && !u.IsStructure)
                        Destroy(u.gameObject);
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
                    break;
                }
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
