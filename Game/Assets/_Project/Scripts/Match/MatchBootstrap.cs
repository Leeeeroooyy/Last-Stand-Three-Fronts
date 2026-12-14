using System.Collections.Generic;
using LastStand.Bots;
using LastStand.CameraControl;
using LastStand.Core;
using LastStand.Creeps;
using LastStand.Economy;
using LastStand.Heroes;
using LastStand.Map;
using LastStand.Net;
using LastStand.Structures;
using LastStand.UI;
using LastStand.Units;
using LastStand.Vision;
using UnityEngine;

namespace LastStand.Match
{
    /// <summary>
    /// Превращает размеченную карту в игровой матч: навешивает боевые компоненты на постройки
    /// (по MapStructure), настраивает защиту по ярусам, фонтаны, спавнер крипов и героя игрока.
    /// Карта может перегенерироваться — вся логика берётся из MatchConfig, а не из сцены.
    /// </summary>
    [DefaultExecutionOrder(-500)]
    [RequireComponent(typeof(MatchManager))]
    public sealed class MatchBootstrap : MonoBehaviour
    {
        [SerializeField] private CreepWaveSpawner creepSpawner;
        [SerializeField] private MobaCameraController cameraController;

        private readonly Dictionary<(TeamSide, Lane, int), Unit> towers = new Dictionary<(TeamSide, Lane, int), Unit>();
        private readonly Dictionary<TeamSide, List<Unit>> tier4 = new Dictionary<TeamSide, List<Unit>>();
        private readonly Dictionary<(TeamSide, Lane), List<Unit>> barracks = new Dictionary<(TeamSide, Lane), List<Unit>>();
        private readonly Dictionary<TeamSide, Unit> ancients = new Dictionary<TeamSide, Unit>();

        private MatchManager match;
        private MatchConfig config;
        private bool localViewReady;

        /// <summary>Сцена карты готова: постройки настроены, системы матча запущены (до появления героев).</summary>
        public static MatchBootstrap Instance { get; private set; }

        private void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
        }

        private void Start()
        {
            match = GetComponent<MatchManager>();
            config = match.Config;
            if (config == null)
            {
                Debug.LogError("[Match] Не назначен MatchConfig. Запустите Last Stand ▸ Gameplay ▸ Build All.", this);
                return;
            }

            Instance = this;
            SetupStructures();
            SetupProtection();

            // Клиент сетевой игры только показывает мир: крипов, лес, погоду, золото и башни ведёт сервер,
            // а героев (и своего тоже) присылает NetMatchSync.
            if (NetworkSession.IsClientOnly)
            {
                MakeWorldReplica();
                // Свои временные номера — в отдельном диапазоне, крипы получат серверные номера.
                UnitRegistry.UseReplicaIdRange();
                var replicaWeather = GetComponent<WeatherSystem>();
                if (replicaWeather == null) replicaWeather = gameObject.AddComponent<WeatherSystem>();
                replicaWeather.InitializeReplica(config.weather);
                AddSoulPath(authority: false);
                gameObject.AddComponent<NetMatchSync>();
                return;
            }

            if (creepSpawner == null)
                creepSpawner = GetComponent<CreepWaveSpawner>();
            if (creepSpawner != null)
                creepSpawner.Initialize(config);

            var economy = GetComponent<MatchEconomy>();
            if (economy == null) economy = gameObject.AddComponent<MatchEconomy>();
            economy.Initialize(config.economy);

            var neutrals = GetComponent<NeutralCampManager>();
            if (neutrals == null) neutrals = gameObject.AddComponent<NeutralCampManager>();
            neutrals.Initialize(config);

            var weather = GetComponent<WeatherSystem>();
            if (weather == null) weather = gameObject.AddComponent<WeatherSystem>();
            weather.Initialize(config.weather);

            AddSoulPath(authority: true);

            // Участник за этим компьютером (в сетевой игре — хост; игроки подключений добавляет NetMatchSync).
            MatchPlayer local = match.AddPlayer(new MatchPlayer
            {
                Id = NetworkSession.HostPlayerId, Name = NetworkSession.IsServer ? "Host" : "Player",
                // В сетевой игре команду хост выбрал в лобби.
                Team = NetworkSession.IsServer ? NetworkSession.HostTeam : config.playerTeam,
                IsLocal = true, AutoAttack = GameSettings.AutoAttack
            });

            // Герой с экрана выбора, иначе — герой по умолчанию из конфига (запуск карты напрямую из редактора).
            HeroDefinition def = MatchSetup.SelectedHero != null && MatchSetup.SelectedHero.prefab != null
                ? MatchSetup.SelectedHero
                : config.playerHero;
            InitializeLocalView(local);
            SpawnHero(local, def);
            SpawnBots(local);

            if (NetworkSession.IsServer)
                gameObject.AddComponent<NetMatchSync>();
        }

        /// <summary>Путь души: душа погибшего героя идёт к святилищу (решает тот, кто ведёт матч).</summary>
        private void AddSoulPath(bool authority)
        {
            var soulPath = GetComponent<SoulPath>();
            if (soulPath == null) soulPath = gameObject.AddComponent<SoulPath>();
            soulPath.Initialize(config.soulPath, config.unitDeathVfx, authority);
        }

        /// <summary>
        /// Боты на пустые места: в одиночной игре — режим «3×3 с ботами», в сетевой — если хост включил это в лобби.
        /// В сети люди появляются позже (когда загрузятся), поэтому места считаются по лобби.
        /// </summary>
        private void SpawnBots(MatchPlayer local)
        {
            if (NetworkSession.IsServer)
            {
                if (!NetworkSession.FillWithBots)
                    return;
                var taken = new List<string>();
                foreach (NetProtocol.LobbyEntry e in NetworkSession.LobbyEntries)
                    if (!string.IsNullOrEmpty(e.HeroName)) taken.Add(e.HeroName);
                foreach (TeamSide team in new[] { TeamSide.Dawn, TeamSide.Dusk })
                {
                    int humans = NetworkSession.CountTeamPlayers(team);
                    MatchBots.Fill(match, this, team, MatchSetup.TeamSize - humans, humans, NetworkSession.BotDifficulty, taken);
                }
                return;
            }
            if (NetworkSession.IsActive || !MatchSetup.SoloWithBots)
                return;
            TeamSide own = local.Team;
            BotDifficulty difficulty = MatchSetup.BotDifficulty;
            MatchBots.Fill(match, this, own, MatchSetup.TeamSize - 1, 1, difficulty);
            MatchBots.Fill(match, this, CombatMath.Opponent(own), MatchSetup.TeamSize, 0, difficulty);
        }

        /// <summary>
        /// То, что зависит от игрока за этим компьютером: туман войны его команды, HUD, миникарта.
        /// У клиента вызывается, когда сервер прислал его героя. Повторный вызов ничего не делает.
        /// </summary>
        public void InitializeLocalView(MatchPlayer local)
        {
            if (localViewReady || local == null || config == null)
                return;
            localViewReady = true;

            var fog = GetComponent<FogOfWar>();
            if (fog == null) fog = gameObject.AddComponent<FogOfWar>();
            fog.Initialize(config.fogOfWar, local.Team);

            EconomyHudView.Attach(config.economy);
            SelectedUnitView.Attach();
            SoulHudView.Attach();
            LastStand.UI.Minimap.MinimapView.Attach();
        }

        /// <summary>
        /// Клиент сетевой игры: постройки становятся копиями серверных — не получают урон здесь,
        /// башни не стреляют сами, фонтан не лечит и не бьёт (всё это считает сервер).
        /// </summary>
        private void MakeWorldReplica()
        {
            foreach (Unit u in UnitRegistry.All)
                if (u != null && u.IsStructure)
                    u.SetReplica(true);
            foreach (TowerAI ai in FindObjectsByType<TowerAI>())
                ai.enabled = false;
            foreach (FountainAura aura in FindObjectsByType<FountainAura>())
                aura.enabled = false;
        }

        // ---------- Постройки ----------

        private void SetupStructures()
        {
            // Порядок FindObjectsByType не гарантирован, а номера построек должны совпадать у сервера
            // и клиентов (приказ «атаковать башню» передаётся номером). Поэтому сортируем по положению.
            var structures = new List<MapStructure>(FindObjectsByType<MapStructure>());
            structures.Sort((a, b) =>
            {
                Vector3 pa = a.transform.position, pb = b.transform.position;
                int c = Mathf.RoundToInt(pa.x * 100f).CompareTo(Mathf.RoundToInt(pb.x * 100f));
                if (c == 0) c = Mathf.RoundToInt(pa.z * 100f).CompareTo(Mathf.RoundToInt(pb.z * 100f));
                if (c == 0) c = ((int)a.Type).CompareTo((int)b.Type);
                return c;
            });

            foreach (MapStructure s in structures)
            {
                switch (s.Type)
                {
                    case StructureType.Tower:
                    {
                        Unit u = MakeStructure(s, UnitKind.Tower, config.TowerStats(s.Tier), $"Tower T{s.Tier}");
                        var attack = s.gameObject.AddComponent<UnitAttack>();
                        Transform crystal = s.transform.Find("Crystal");
                        attack.Configure(config.TowerProjectile(s.Team), crystal != null ? crystal : s.transform);
                        s.gameObject.AddComponent<TowerAI>();
                        if (s.Tier >= 4)
                        {
                            if (!tier4.TryGetValue(s.Team, out var list)) tier4[s.Team] = list = new List<Unit>();
                            list.Add(u);
                        }
                        else
                            towers[(s.Team, s.Lane, s.Tier)] = u;
                        break;
                    }
                    case StructureType.BarracksMelee:
                    case StructureType.BarracksRanged:
                    {
                        bool melee = s.Type == StructureType.BarracksMelee;
                        Unit u = MakeStructure(s, UnitKind.Barracks,
                            melee ? config.barracksMeleeStats : config.barracksRangedStats,
                            melee ? "Melee Barracks" : "Ranged Barracks");
                        if (!barracks.TryGetValue((s.Team, s.Lane), out var list))
                            barracks[(s.Team, s.Lane)] = list = new List<Unit>();
                        list.Add(u);
                        break;
                    }
                    case StructureType.Ancient:
                        ancients[s.Team] = MakeStructure(s, UnitKind.Ancient, config.ancientStats, "Ancient");
                        break;
                    case StructureType.Fountain:
                    {
                        var aura = s.gameObject.AddComponent<FountainAura>();
                        aura.Configure(s.Team, config.fountainRadius, config.fountainHealPercent,
                            config.fountainManaPercent, config.fountainDamagePerSecond);
                        break;
                    }
                    case StructureType.HeroSpawn:
                        match.RegisterHeroSpawn(s.Team, s.transform);
                        break;
                }
            }
        }

        private int nextStructureId = UnitRegistry.StructureIdBase;

        private Unit MakeStructure(MapStructure s, UnitKind kind, UnitStats stats, string title)
        {
            GameObject go = s.gameObject;
            var unit = go.GetComponent<Unit>();
            if (unit == null) unit = go.AddComponent<Unit>();
            UnitRegistry.Reassign(unit, ++nextStructureId);

            // Радиус и высота полоски — из коллайдера модели.
            float radius = 2f, height = 6f;
            var col = go.GetComponent<Collider>();
            if (col != null)
            {
                Bounds b = col.bounds;
                radius = Mathf.Max(b.extents.x, b.extents.z);
                height = b.max.y - go.transform.position.y;
            }

            string side = s.Team == TeamSide.Dawn ? "Dawn" : "Dusk";
            string lane = s.Lane != Lane.None ? $" ({s.Lane})" : string.Empty;
            unit.Setup($"{side} {title}{lane}", kind, s.Team, stats, radius, height + 1.4f);

            go.AddComponent<StructureGuard>();
            var destruction = go.AddComponent<StructureDestruction>();
            destruction.DestroyedVfx = config.structureDestroyedVfx;
            return unit;
        }

        /// <summary>Правила неуязвимости: T2←T1, T3←T2, казармы←T3, T4←любая T3, Ancient←обе T4.</summary>
        private void SetupProtection()
        {
            foreach (var pair in towers)
            {
                (TeamSide side, Lane lane, int tier) = pair.Key;
                if (tier > 1 && towers.TryGetValue((side, lane, tier - 1), out Unit outer))
                    pair.Value.GetComponent<StructureGuard>().SetProtectors(GuardRule.AllDestroyed, new[] { outer });
            }

            foreach (var pair in barracks)
            {
                (TeamSide side, Lane lane) = pair.Key;
                if (!towers.TryGetValue((side, lane, 3), out Unit t3))
                    continue;
                foreach (Unit b in pair.Value)
                    b.GetComponent<StructureGuard>().SetProtectors(GuardRule.AllDestroyed, new[] { t3 });
            }

            foreach (var pair in tier4)
            {
                var t3s = new List<Unit>();
                foreach (Lane lane in new[] { Lane.Top, Lane.Mid, Lane.Bot })
                    if (towers.TryGetValue((pair.Key, lane, 3), out Unit t3))
                        t3s.Add(t3);
                foreach (Unit t4 in pair.Value)
                    t4.GetComponent<StructureGuard>().SetProtectors(GuardRule.AnyDestroyed, t3s);
            }

            foreach (var pair in ancients)
                if (tier4.TryGetValue(pair.Key, out var t4s))
                    pair.Value.GetComponent<StructureGuard>().SetProtectors(GuardRule.AllDestroyed, t4s);
        }

        // ---------- Герои игроков ----------

        /// <summary>
        /// Создать героя участника у точки возрождения его команды (или в указанной точке).
        /// replica = true — копия героя, которого ведёт сервер: двигается по данным из сети, сама ничего не решает.
        /// Номер юнита героя — UnitRegistry.HeroIdBase + номер игрока, одинаковый на сервере и у клиентов.
        /// </summary>
        public Unit SpawnHero(MatchPlayer player, HeroDefinition def, bool replica = false,
            Vector3? position = null, Quaternion? rotation = null)
        {
            if (player == null)
                return null;
            if (def == null || def.prefab == null)
            {
                Debug.LogWarning($"[Match] Нет героя для игрока {player}: в MatchConfig не задан герой игрока.", this);
                return null;
            }

            Transform spawn = match.GetHeroSpawn(player.Team);
            Vector3 pos = position ?? (spawn != null ? spawn.position : Vector3.zero);
            Quaternion rot = rotation ?? (spawn != null ? spawn.rotation : Quaternion.identity);

            GameObject go = Instantiate(def.prefab, pos, rot);
            go.name = $"Hero {def.heroName} ({player.Name})";
            var hero = go.GetComponent<Hero>();
            hero.Initialize(def, player.Team);
            player.HeroDefinition = def;
            UnitRegistry.Reassign(hero.Unit, UnitRegistry.HeroIdBase + player.Id);

            var motor = go.GetComponent<UnitMotor>();
            if (replica)
                MakeHeroReplica(hero);
            else
                motor.EnsureOnNavMesh();

            match.AssignHero(player, hero.Unit);

            if (player.IsLocal)
            {
                if (cameraController == null)
                    cameraController = FindAnyObjectByType<MobaCameraController>();
                if (cameraController != null)
                {
                    cameraController.FollowTarget = go.transform;
                    cameraController.CenterOn(go.transform.position);
                }
            }
            return hero.Unit;
        }

        /// <summary>Герой-копия: без своих решений (приказы, автоатака, свиток), положение — из сети.</summary>
        private static void MakeHeroReplica(Hero hero) => MakeUnitReplica(hero.Unit);

        /// <summary>
        /// Клиент сетевой игры: юнит (герой, крип, нейтрал) становится копией серверного — без своих решений
        /// (ИИ, приказы, свиток), без урона и смерти здесь, положение — из снимков сервера (NetUnitReplica).
        /// UnitAttack остаётся включённым: по событиям сервера он показывает замах, удар и снаряд.
        /// </summary>
        public static void MakeUnitReplica(Unit unit)
        {
            if (unit == null)
                return;
            unit.SetReplica(true);
            var motor = unit.GetComponent<UnitMotor>();
            if (motor != null) motor.SetRemoteDriven(true);
            foreach (MonoBehaviour behaviour in unit.GetComponents<MonoBehaviour>())
                if (behaviour is CreepAI || behaviour is NeutralCreepAI || behaviour is NeutralAbilities
                    || behaviour is HeroController || behaviour is HeroTeleport)
                    behaviour.enabled = false;
            if (motor != null && unit.GetComponent<NetUnitReplica>() == null)
                unit.gameObject.AddComponent<NetUnitReplica>();
        }
    }
}
