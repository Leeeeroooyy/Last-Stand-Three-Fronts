using System.Collections.Generic;
using LastStand.Abilities;
using LastStand.Core;
using LastStand.Creeps;
using LastStand.Economy;
using LastStand.Heroes;
using LastStand.Map;
using LastStand.Match;
using LastStand.Structures;
using LastStand.Vision;
using UnityEngine;

namespace LastStand.Bots
{
    /// <summary>
    /// ИИ героя. Работает там, где идёт матч (одиночная игра или сервер), и управляет героем теми же
    /// приказами, что и игрок (PlayerCommandExecutor) — поэтому в сети бот ничем не отличается от человека.
    ///
    /// Линия: стоит за своими крипами, добивает, не лезет под вражескую башню без своих крипов, ломает башни с волной.
    /// Лес: когда на линии пусто, чистит лагерь, который ему по силам.
    /// Бой: сравнивает силу своих и чужих героев рядом (с учётом башен), бьёт одну цель вместе с союзниками,
    /// начинает с оглушения и замедления, добивает, не ныряет под башню без уверенности, уходит прыжком;
    /// идёт на помощь союзнику или своей башне.
    /// Остальное: отступает к фонтану (свитком или пешком), лечится, покупает предметы, изучает способности.
    /// Сложность (BotDifficulty) меняет реакцию, точность добиваний, смелость и командную игру.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BotBrain : MonoBehaviour
    {
        private const float HealedHealth = 0.9f;
        private const float HealedMana = 0.6f;
        private const float FightRadius = 16f;
        private const float LaneBehind = 4f;

        // Порядок покупок по роли героя (id предметов из EconomySettings). Чего нет в магазине — пропускается.
        private static readonly string[] CarryBuild = { "wayfarer_boots", "quick_gloves", "broadblade", "swift_treads", "vital_stone", "sunforged_edge" };
        private static readonly string[] TankBuild = { "iron_buckler", "vital_stone", "wayfarer_boots", "ring_of_vigor", "warden_cloak", "bastion_plate" };
        private static readonly string[] SupportBuild = { "arcane_crystal", "wayfarer_boots", "warden_cloak", "ring_of_vigor", "astral_mantle" };

        /// <summary>Все боты матча — чтобы бить одну цель вместе.</summary>
        private static readonly List<BotBrain> all = new List<BotBrain>();
        /// <summary>Линия, которую команда толкает вместе (после GroupAfter), и когда её выбрали.</summary>
        private static readonly Dictionary<TeamSide, (Lane lane, float pickedAt)> pushLanes = new Dictionary<TeamSide, (Lane, float)>();

        private MatchPlayer player;
        private Lane lane;
        private BotDifficulty difficulty = BotDifficulty.Normal;
        private BotTuning tuning = BotTuning.For(BotDifficulty.Normal);
        private Unit unit;
        private Hero hero;
        private HeroController controller;
        private HeroAbilities abilities;
        private HeroProgression progression;
        private HeroInventory inventory;
        private HeroTeleport teleport;
        private NeutralCampManager neutrals;

        private readonly List<Vector3> path = new List<Vector3>();
        private readonly List<float> pathDistance = new List<float>();
        private readonly List<Unit> scratch = new List<Unit>();
        private readonly List<Unit> scratch2 = new List<Unit>();
        private readonly List<Unit> fightAllies = new List<Unit>();
        private readonly List<Unit> fightEnemies = new List<Unit>();
        private readonly List<int> castOrder = new List<int>(HeroAbilities.SlotCount);
        private readonly Dictionary<Unit, CreepAI> creepAi = new Dictionary<Unit, CreepAI>();
        private readonly Dictionary<Unit, (TeamSide team, Lane lane)> structures = new Dictionary<Unit, (TeamSide, Lane)>();
        private readonly System.Random rng = new System.Random();

        private float nextThink;
        private bool retreating;
        private bool openingBought;
        private Vector3 lastMove = new Vector3(float.NaN, 0f, float.NaN);
        private float castLockUntil;
        private Vector3? fountain;
        private float healingSince = -1f;
        private NeutralCamp jungleCamp;
        private float jungleCheckAt;
        private Unit chaseTarget;
        private float chaseUntil;

        /// <summary>Участник, за которого играет бот.</summary>
        public MatchPlayer Player => player;
        public Lane Lane => lane;
        public BotDifficulty Difficulty => difficulty;
        /// <summary>Бот отступает к фонтану (для тестов и отладки).</summary>
        public bool IsRetreating => retreating;
        /// <summary>Вражеский герой, которого бот сейчас бьёт (null — не в бою).</summary>
        public Unit FightTarget { get; private set; }
        /// <summary>Лагерь леса, который бот сейчас чистит (null — не в лесу).</summary>
        public bool IsJungling => jungleCamp != null;
        /// <summary>Сколько лагерей бот зачистил (для тестов и отладки).</summary>
        public int CampsCleared { get; private set; }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            all.Clear();
            pushLanes.Clear();
        }

        /// <summary>Посадить бота на героя участника (повторный вызов меняет линию и сложность).</summary>
        public static BotBrain Attach(MatchPlayer player, Lane lane, BotDifficulty difficulty)
        {
            if (player == null || player.Hero == null)
                return null;
            var brain = player.Hero.GetComponent<BotBrain>();
            if (brain == null) brain = player.Hero.gameObject.AddComponent<BotBrain>();
            brain.player = player;
            brain.difficulty = difficulty;
            brain.tuning = BotTuning.For(difficulty);
            brain.SetLane(lane);
            return brain;
        }

        /// <summary>Снять бота с героя (игрок вернулся). Герой останавливается.</summary>
        public static void Detach(Unit heroUnit)
        {
            if (heroUnit == null || !heroUnit.TryGetComponent(out BotBrain brain))
                return;
            Destroy(brain);
            if (heroUnit.TryGetComponent(out HeroController c))
                c.IssueStop();
        }

        private void Awake()
        {
            unit = GetComponent<Unit>();
            hero = GetComponent<Hero>();
            controller = GetComponent<HeroController>();
            abilities = GetComponent<HeroAbilities>();
            progression = GetComponent<HeroProgression>();
            inventory = GetComponent<HeroInventory>();
            teleport = GetComponent<HeroTeleport>();
            neutrals = FindAnyObjectByType<NeutralCampManager>();
            nextThink = Time.time + Random.Range(0.3f, 0.8f);
        }

        private void OnEnable() => all.Add(this);
        private void OnDisable() => all.Remove(this);

        private void SetLane(Lane value)
        {
            lane = value;
            path.Clear();
            pathDistance.Clear();
            foreach (LanePath p in FindObjectsByType<LanePath>())
            {
                if (p.Lane != lane)
                    continue;
                float total = 0f;
                for (int i = 0; i < p.Count; i++)
                {
                    Vector3 point = p.GetPoint(i, unit.Team);
                    if (path.Count > 0) total += CombatMath.FlatDistance(path[path.Count - 1], point);
                    path.Add(point);
                    pathDistance.Add(total);
                }
                break;
            }

            structures.Clear();
            fountain = null;
            foreach (MapStructure s in FindObjectsByType<MapStructure>())
            {
                if (s.TryGetComponent(out Unit u) && u.IsStructure)
                    structures[u] = (s.Team, s.Lane);
                else if (s.Type == StructureType.Fountain && s.Team == unit.Team)
                    fountain = s.transform.position;
            }
        }

        private void Update()
        {
            if (player == null || unit == null || Time.time < nextThink)
                return;
            nextThink = Time.time + tuning.ThinkInterval;
            MatchManager match = MatchManager.Instance;
            if (match == null || match.Phase == MatchPhase.Ended)
                return;
            Think(match);
        }

        // ================= Решения =================

        private void Think(MatchManager match)
        {
            LearnAbilities();
            FightTarget = null;

            if (!unit.IsAlive)
            {
                // Мёртвый герой покупает прямо из фонтана.
                retreating = false;
                jungleCamp = null;
                Shop();
                return;
            }
            if (teleport != null && teleport.IsChanneling)
                return;
            if (controller != null && controller.Channeling)
                return;

            Vector3 home = Fountain(match);
            // Лечит аура фонтана — стоять надо почти в его центре, а не у точки возрождения рядом.
            float auraRadius = match.Config != null ? match.Config.fountainRadius : 8f;
            bool atFountain = CombatMath.FlatDistance(unit.Position, home) < Mathf.Max(2f, auraRadius - 2f);
            if (inventory != null && inventory.InShopRange)
                Shop();

            UseConsumables();

            // ----- Оценка боя рядом -----
            GatherFight(unit.Position);
            float ratio = PowerRatio(unit.Position, withCreeps: false);
            // Нападать сильный бот решает с учётом крипов (нападение на героя натравливает их на нас),
            // а вот уходить с линии из-за одних крипов не стоит — он терял бы фарм.
            float engageRatio = tuning.CountsCreeps ? PowerRatio(unit.Position, withCreeps: true) : ratio;
            float hp = unit.HealthFraction;

            // ----- Добивание (сильный бот) -----
            // Почти мёртвый враг в паре шагов и убивается прямо сейчас — не уходим, а добиваем.
            Unit finish = tuning.Commits ? FinishTarget(hp) : null;
            if (finish != null)
            {
                retreating = false;
                healingSince = -1f;
                FightTarget = finish;
                jungleCamp = null;
                if (CastInProgress())
                    return;
                if (!TryCastAt(finish, vsHero: true))
                    Attack(finish);
                return;
            }

            // ----- Отступление -----
            bool losing = fightEnemies.Count > 0 && ratio < 0.6f;
            // Рядом вражеский герой — его прокаст снимает треть здоровья за секунду, уходим чуть раньше
            // (лёгкий бот этого не понимает — его и должно быть проще поймать).
            bool careful = difficulty != BotDifficulty.Easy;
            float retreatAt = tuning.RetreatHealth + (careful && fightEnemies.Count > 0 ? 0.1f : 0f);
            if (hp < retreatAt || (hp < 0.45f && losing) || WantsToShop())
                retreating = true;
            if (retreating)
            {
                jungleCamp = null;
                if (atFountain)
                {
                    if (healingSince < 0f) healingSince = Time.time;
                    // Страховка: дольше 30 с у фонтана не стоим, даже если что-то не долечилось.
                    if ((hp >= HealedHealth && unit.ManaFraction >= HealedMana) || Time.time - healingSince > 30f)
                    {
                        retreating = false;
                        healingSince = -1f;
                    }
                    else
                    {
                        Hold();
                        return;
                    }
                }
                else
                {
                    healingSince = -1f;
                    Retreat(home);
                    return;
                }
            }

            // Приказ применить способность уже отдан — даём герою его выполнить.
            if (CastInProgress())
                return;

            // ----- Бой с героями -----
            Unit target = ChooseFightTarget(engageRatio);
            // Раненый враг убегает — не бросаем его сразу.
            if (target == null && chaseTarget != null && Time.time < chaseUntil && ChaseStillWorth(chaseTarget))
                target = chaseTarget;
            if (target != null && target != chaseTarget && target.HealthFraction < 0.4f)
            {
                chaseTarget = target;
                chaseUntil = Time.time + tuning.ChaseTime;
            }
            if (target != null)
            {
                FightTarget = target;
                jungleCamp = null;
                if (TryCastAt(target, vsHero: true))
                    return;
                Attack(target);
                return;
            }
            // Нас бьёт вражеский герой, а нападать невыгодно — не стоим под ударами:
            // при равных силах отвечаем, иначе отходим из-под удара.
            Unit attacker = careful ? HeroAttackingMe() : null;
            if (attacker != null)
            {
                FightTarget = attacker;
                jungleCamp = null;
                if (engageRatio >= (tuning.Commits ? 0.7f : 0.85f) && hp > 0.5f)
                {
                    if (!TryCastAt(attacker, vsHero: true))
                        Attack(attacker);
                    return;
                }
                FightTarget = null;
                Vector3 away = path.Count >= 2 ? PointAtDistance(Progress(unit.Position) - 10f) : home;
                if (!TryEscapeLeap(away))
                    MoveTo(away);
                return;
            }
            if (losing && hp < 0.7f)
            {
                // Враги сильнее — назад к своей башне (или к фонтану, если линии нет).
                jungleCamp = null;
                Vector3 back = path.Count >= 2 ? PointAtDistance(Progress(unit.Position) - 12f) : home;
                if (!TryEscapeLeap(back))
                    MoveTo(back);
                return;
            }

            // ----- Помощь союзникам и своим башням -----
            if (tuning.HelpsAllies && hp > 0.55f && TryHelp())
                return;

            // ----- Поздняя игра: вся команда толкает одну линию -----
            if (tuning.GroupAfter > 0f && match.MatchTime >= tuning.GroupAfter)
            {
                Lane push = TeamPushLane(match);
                if (push != lane && push != Lane.None)
                {
                    SetLane(push);
                    jungleCamp = null;
                }
            }

            // ----- Линия -----
            if (path.Count < 2)
            {
                AttackMoveTo(EnemyBase(match));
                return;
            }

            // В лесу — доделываем лагерь.
            if (jungleCamp != null && Jungle())
                return;

            // Далеко от линии (после возрождения) — свитком к своей постройке на линии.
            Vector3 laneSpot = LaneSpot();
            if (CombatMath.FlatDistance(unit.Position, laneSpot) > 45f && TryTeleportTo(laneSpot))
                return;

            // Опасно: вражеская башня бьёт или достанет, а своих крипов под ней нет.
            Unit dangerTower = DangerousTower();
            if (dangerTower != null)
            {
                MoveTo(PointAtDistance(Mathf.Min(Progress(unit.Position), Progress(dangerTower.Position)) - dangerTower.AttackRange - dangerTower.Radius - 4f));
                return;
            }

            // Своя волна справляется (или на линии пусто) — сходить в лес за лагерем по силам.
            if (tuning.Jungles && Time.time >= jungleCheckAt)
            {
                jungleCheckAt = Time.time + 3f;
                if (LaneHoldsWithoutMe() && StartJungle())
                    return;
            }

            if (Farm())
                return;

            if (PushStructure())
                return;

            MoveTo(laneSpot);
        }

        // ================= Бой =================

        /// <summary>Живые видимые герои рядом: свои (вместе с этим) и чужие.</summary>
        private void GatherFight(Vector3 center)
        {
            fightAllies.Clear();
            fightEnemies.Clear();
            foreach (Unit u in UnitRegistry.All)
            {
                if (!u.IsHero || !u.IsAlive || CombatMath.FlatDistance(center, u.Position) > FightRadius)
                    continue;
                if (u.Team == unit.Team)
                    fightAllies.Add(u);
                else if (Visible(u) && !u.IsInvulnerable)
                    fightEnemies.Add(u);
            }
            if (!fightAllies.Contains(unit))
                fightAllies.Add(unit);
        }

        /// <summary>
        /// Сила своих к силе чужих рядом: (сумма здоровья) × (сумма урона в секунду), как в законе Ланчестера.
        /// Башни, которые достают до места боя, добавляют урон своей стороне. Нет врагов — бесконечность.
        /// </summary>
        private float PowerRatio(Vector3 center, bool withCreeps)
        {
            if (fightEnemies.Count == 0)
                return float.MaxValue;
            float ourHp = 0f, ourDps = 0f, theirHp = 0f, theirDps = 0f;
            foreach (Unit u in fightAllies) { ourHp += u.Health; ourDps += Dps(u); }
            foreach (Unit u in fightEnemies) { theirHp += u.Health; theirDps += Dps(u); }
            foreach (var pair in structures)
            {
                Unit t = pair.Key;
                if (t == null || !t.IsAlive || t.Kind != UnitKind.Tower)
                    continue;
                if (CombatMath.FlatDistance(center, t.Position) > t.AttackRange + t.Radius + 2f)
                    continue;
                if (t.Team == unit.Team) ourDps += Dps(t);
                else theirDps += Dps(t);
            }
            if (withCreeps)
            {
                // Нападение на героя натравливает на нас его крипов; свои крипы помогают так же.
                // Крипы распыляют удары по разным целям, поэтому считаем их урон с коэффициентом.
                UnitRegistry.Query(center, 8f, unit.Team, TeamFilter.Enemies, scratch2);
                foreach (Unit c in scratch2)
                    if (c.Kind == UnitKind.Creep && c.Team != TeamSide.Neutral)
                        theirDps += Dps(c) * 0.7f;
                UnitRegistry.Query(center, 8f, unit.Team, TeamFilter.Allies, scratch2);
                foreach (Unit c in scratch2)
                    if (c.Kind == UnitKind.Creep)
                        ourDps += Dps(c) * 0.5f;
            }
            return ourHp * ourDps / Mathf.Max(1f, theirHp * theirDps);
        }

        private static float Dps(Unit u) => u.AverageDamage / Mathf.Max(0.2f, u.AttackInterval);

        /// <summary>
        /// Вражеский герой, на которого стоит нападать (null — драться невыгодно). Предпочитает цель, которую уже бьют
        /// союзники, оглушённую и слабую; убийство наверняка разрешает драку и при чуть меньшей силе.
        /// </summary>
        private Unit ChooseFightTarget(float ratio)
        {
            if (fightEnemies.Count == 0)
                return null;
            float hp = unit.HealthFraction;
            int creepsAround = CountEnemyCreeps(unit.Position, 7f);
            bool towerOnMe = TowerShootingMe();
            Unit best = null;
            float bestScore = float.MaxValue;
            foreach (Unit e in fightEnemies)
            {
                bool killable = CanBurst(e);
                bool strongEnough = ratio >= tuning.EngageRatio;
                bool worthIt = killable ? ratio >= tuning.EngageRatio * 0.6f && hp > 0.3f
                    : strongEnough && hp > 0.45f && (creepsAround < 3 || fightAllies.Count > 1);
                if (!worthIt)
                    continue;
                // Сильный бот не лезет к герою, который стоит в своей волне: крипы переключатся на нас.
                if (tuning.CountsCreeps && CountEnemyCreeps(e.Position, 5f) >= 3 && !(killable && hp > 0.5f))
                    continue;
                // Под вражескую башню — только смелым ботам, только добить почти мёртвого и только со здоровьем.
                if (IsUnderEnemyTower(e.Position, 1f) && !(tuning.Dives && killable && e.HealthFraction < 0.2f && hp > 0.6f))
                    continue;
                // Башня уже бьёт нас — бросаем погоню, если не добиваем прямо сейчас.
                if (towerOnMe && !(killable && e.HealthFraction < 0.12f))
                    continue;
                float score = CombatMath.EdgeDistance(unit, e) * 0.5f + e.Health / Mathf.Max(1f, unit.AverageDamage);
                if (e.IsStunned || e.IsRooted) score -= 6f;
                score -= 5f * AlliesFocusing(e);
                if (killable) score -= 8f;
                if (score < bestScore)
                {
                    bestScore = score;
                    best = e;
                }
            }
            return best;
        }

        /// <summary>
        /// Враг, которого надо добить прямо сейчас: рядом, почти мёртвый, убивается готовым уроном, а мы переживём
        /// пару секунд размена. Под башню — только если он совсем при смерти и башня ещё не бьёт нас.
        /// </summary>
        private Unit FinishTarget(float hp)
        {
            if (fightEnemies.Count == 0)
                return null;
            // Совсем на дне здоровья добиваем, только если рядом союзник прикроет.
            if (hp < (fightAllies.Count > 1 ? 0.18f : 0.25f))
                return null;
            bool towerOnMe = TowerShootingMe();
            Unit best = null;
            float bestHealth = float.MaxValue;
            foreach (Unit e in fightEnemies)
            {
                if (CombatMath.EdgeDistance(unit, e) > unit.AttackRange + 4f)
                    continue;
                if (e.HealthFraction > 0.3f || e.HealthFraction > hp || !CanBurst(e))
                    continue;
                // Добивать посреди вражеской волны — только со здоровьем.
                if (CountEnemyCreeps(e.Position, 5f) >= 3 && hp < 0.5f)
                    continue;
                // Чужие герои рядом с ним успеют убить нас раньше.
                if (fightEnemies.Count > fightAllies.Count + 1)
                    continue;
                if (IsUnderEnemyTower(e.Position, 0f) && (towerOnMe || e.HealthFraction > 0.15f || hp < 0.35f))
                    continue;
                if (towerOnMe && hp < 0.3f)
                    continue;
                if (e.Health < bestHealth)
                {
                    bestHealth = e.Health;
                    best = e;
                }
            }
            return best;
        }

        /// <summary>Вражеский герой рядом, который сейчас бьёт именно нас.</summary>
        private Unit HeroAttackingMe()
        {
            foreach (Unit e in fightEnemies)
            {
                if (CombatMath.EdgeDistance(unit, e) > e.AttackRange + 1.5f)
                    continue;
                HeroController c = e.GetComponent<HeroController>();
                if (c != null && c.AttackTarget == unit)
                    return e;
            }
            return null;
        }

        /// <summary>Продолжать ли погоню: цель жива и видна, рядом, не под башней (кроме смелых), нас башня не бьёт.</summary>
        private bool ChaseStillWorth(Unit target)
        {
            if (target == null || !target.IsAlive || !Visible(target) || target.IsInvulnerable)
                return false;
            if (CombatMath.FlatDistance(unit.Position, target.Position) > FightRadius + 4f)
                return false;
            if (TowerShootingMe() || unit.HealthFraction < tuning.RetreatHealth + 0.1f)
                return false;
            return !IsUnderEnemyTower(target.Position, 0f) || (tuning.Dives && target.HealthFraction < 0.15f && unit.HealthFraction > 0.6f);
        }

        /// <summary>
        /// Линия для общего натиска: где у противника осталось меньше всего башен (при равенстве — центр).
        /// Выбирается раз в 90 с на всю команду, чтобы боты не разбредались.
        /// </summary>
        private Lane TeamPushLane(MatchManager match)
        {
            if (pushLanes.TryGetValue(unit.Team, out var picked) && Time.time - picked.pickedAt < 90f)
                return picked.lane;
            Lane best = Lane.Mid;
            int bestCount = int.MaxValue;
            foreach (Lane l in new[] { Lane.Mid, Lane.Top, Lane.Bot })
            {
                int count = 0;
                foreach (var pair in structures)
                    if (pair.Key != null && pair.Key.IsAlive && pair.Value.team != unit.Team && pair.Value.lane == l &&
                        pair.Key.Kind == UnitKind.Tower)
                        count++;
                if (count < bestCount)
                {
                    bestCount = count;
                    best = l;
                }
            }
            pushLanes[unit.Team] = (best, Time.time);
            return best;
        }

        /// <summary>Сколько других ботов уже бьют эту цель.</summary>
        private int AlliesFocusing(Unit target)
        {
            int n = 0;
            foreach (BotBrain b in all)
                if (b != this && b.unit != null && b.unit.Team == unit.Team && b.FightTarget == target)
                    n++;
            return n;
        }

        /// <summary>Убьём ли цель готовыми способностями и парой ударов.</summary>
        private bool CanBurst(Unit target)
        {
            float damage = unit.AverageDamage * CombatMath.ArmorMultiplier(target.Armor) * 3f;
            // Сильный бот учитывает и способности, которые вот-вот откатятся.
            float soon = difficulty == BotDifficulty.Hard ? 2f : 0f;
            if (abilities != null)
                for (int i = 0; i < abilities.Count; i++)
                {
                    AbilityCastError error = abilities.CanCast(i);
                    bool ready = error == AbilityCastError.None ||
                                 (error == AbilityCastError.OnCooldown && abilities[i].CooldownRemaining <= soon);
                    if (ready)
                        damage += BotAbilityInfo.Of(abilities[i].Definition).Damage(abilities[i].Level) * (1f - target.MagicResist);
                }
            // Помощь союзников рядом.
            damage += (fightAllies.Count - 1) * unit.AverageDamage * 2f;
            return damage >= target.Health;
        }

        /// <summary>Союзник рядом дерётся или нашу башню ломают герои — идём туда.</summary>
        private bool TryHelp()
        {
            Vector3? spot = null;
            float best = 38f;
            foreach (Unit ally in UnitRegistry.All)
            {
                if (!ally.IsHero || !ally.IsAlive || ally == unit || ally.Team != unit.Team)
                    continue;
                float d = CombatMath.FlatDistance(unit.Position, ally.Position);
                if (d > best || d < FightRadius - 2f)
                    continue;
                if (NearestEnemyHero(ally.Position, 9f) != null && !IsUnderEnemyTower(ally.Position, 0f))
                {
                    best = d;
                    spot = ally.Position;
                }
            }
            if (spot == null)
            {
                foreach (var pair in structures)
                {
                    Unit t = pair.Key;
                    if (t == null || !t.IsAlive || t.Team != unit.Team || t.Kind != UnitKind.Tower)
                        continue;
                    float d = CombatMath.FlatDistance(unit.Position, t.Position);
                    if (d > 45f || d < 8f)
                        continue;
                    if (NearestEnemyHero(t.Position, t.AttackRange + t.Radius + 2f) != null)
                    {
                        spot = t.Position;
                        break;
                    }
                }
            }
            if (spot == null)
                return false;
            jungleCamp = null;
            MoveTo(spot.Value);
            return true;
        }

        private Unit NearestEnemyHero(Vector3 center, float radius)
        {
            Unit best = null;
            float bestDistance = radius;
            foreach (Unit u in UnitRegistry.All)
            {
                if (!u.IsHero || !u.IsAlive || u.Team == unit.Team || !Visible(u))
                    continue;
                float d = CombatMath.FlatDistance(center, u.Position);
                if (d <= bestDistance)
                {
                    bestDistance = d;
                    best = u;
                }
            }
            return best;
        }

        private bool Visible(Unit u)
        {
            FogOfWar fog = FogOfWar.Instance;
            return fog == null || fog.IsUnitVisibleTo(unit.Team, u);
        }

        // ================= Лес =================

        /// <summary>Выбрать лагерь, который по силам и не опасен, и пойти его чистить.</summary>
        private bool StartJungle()
        {
            if (neutrals == null || progression == null || progression.Level < 3 || unit.HealthFraction < 0.6f)
                return false;
            if (NearestEnemyHero(unit.Position, 22f) != null)
                return false;

            NeutralCamp best = null;
            float bestCost = float.MaxValue;
            Vector3 ownBase = Fountain(MatchManager.Instance);
            Vector3 enemyBase = EnemyBase(MatchManager.Instance);
            foreach (NeutralCamp camp in neutrals.Camps)
            {
                if (camp.IsCleared)
                    continue;
                float d = CombatMath.FlatDistance(unit.Position, camp.Center);
                if (d > 42f)
                    continue;
                // Свой лес — ближе к своей базе; в чужой ходит только смелый бот.
                bool ownJungle = CombatMath.FlatDistance(camp.Center, ownBase) < CombatMath.FlatDistance(camp.Center, enemyBase);
                if (!ownJungle && !tuning.Dives)
                    continue;
                if (IsUnderEnemyTower(camp.Center, 4f) || NearestEnemyHero(camp.Center, 16f) != null)
                    continue;
                if (!CampAffordable(camp, out float killTime))
                    continue;
                float cost = d / Mathf.Max(1f, unit.MoveSpeed) + killTime;
                if (cost < bestCost)
                {
                    bestCost = cost;
                    best = camp;
                }
            }
            if (best == null)
                return false;
            jungleCamp = best;
            return Jungle();
        }

        /// <summary>Своих крипов на линии рядом заметно больше, чем чужих (или чужих нет) — линия обойдётся без героя.</summary>
        private bool LaneHoldsWithoutMe()
        {
            int enemies = CountEnemyCreeps(unit.Position, 20f);
            if (enemies == 0)
                return true;
            int allies = 0;
            UnitRegistry.Query(unit.Position, 20f, unit.Team, TeamFilter.Allies, scratch2);
            foreach (Unit c in scratch2)
                if (c.Kind == UnitKind.Creep) allies++;
            return allies >= enemies + 2;
        }

        /// <summary>
        /// Хватит ли здоровья на лагерь: время убийства = здоровье лагеря / наш урон в секунду, полученный урон ≈
        /// урон лагеря × время × 0,6 (крипы умирают по очереди). После лагеря должно остаться больше 35% здоровья.
        /// </summary>
        private bool CampAffordable(NeutralCamp camp, out float killTime)
        {
            float campHp = 0f, campDps = 0f, armor = 0f;
            int alive = 0;
            foreach (Unit m in camp.Members)
            {
                if (m == null || !m.IsAlive) continue;
                campHp += m.Health;
                campDps += Dps(m) * CombatMath.ArmorMultiplier(unit.Armor);
                armor += m.Armor;
                alive++;
            }
            killTime = 0f;
            if (alive == 0)
                return false;
            float myDps = Dps(unit) * CombatMath.ArmorMultiplier(armor / alive);
            killTime = campHp / Mathf.Max(1f, myDps);
            float taken = campDps * killTime * 0.6f;
            return unit.Health - taken > unit.MaxHealth * 0.35f && killTime < 45f;
        }

        /// <summary>Чистить выбранный лагерь: бить самого слабого крипа лагеря. false — лагерь пуст или пора уходить.</summary>
        private bool Jungle()
        {
            NeutralCamp camp = jungleCamp;
            if (camp == null || camp.IsCleared)
            {
                if (camp != null)
                {
                    CampsCleared++;
                    // Лагерь зачищен — обратно на линию, следующий не раньше чем через 20 с.
                    jungleCheckAt = Time.time + 20f;
                }
                jungleCamp = null;
                return false;
            }
            // Здоровье тает быстрее, чем ожидалось, — уходим.
            if (unit.HealthFraction < 0.4f && !CampAffordable(camp, out _))
            {
                jungleCamp = null;
                return false;
            }
            Unit weakest = null;
            int alive = 0;
            foreach (Unit m in camp.Members)
            {
                if (m == null || !m.IsAlive || m.IsInvulnerable) continue;
                alive++;
                if (weakest == null || m.Health < weakest.Health) weakest = m;
            }
            if (weakest == null)
            {
                jungleCamp = null;
                return false;
            }
            if (alive >= 2 && tuning.FarmsWithAbilities && unit.ManaFraction > 0.5f && TryCastOnCreeps(neutralsToo: true))
                return true;
            Attack(weakest);
            return true;
        }

        // ================= Линия и крипы =================

        /// <summary>Добивания: бьём крипа, которого убьёт один удар; ждём, если скоро будет можно; иначе толкаем волну.</summary>
        private bool Farm()
        {
            float range = unit.AttackRange + unit.Radius + 5f;
            UnitRegistry.Query(unit.Position, range, unit.Team, TeamFilter.Enemies, scratch);
            Unit lastHit = null, weakest = null;
            bool waitForLastHit = false;
            int creeps = 0;
            // Слабый бот ошибается в оценке «добью ли».
            float misjudge = 1f - tuning.LastHitError + (float)rng.NextDouble() * tuning.LastHitError * 1.4f;
            foreach (Unit c in scratch)
            {
                if (c.Kind != UnitKind.Creep || c.Team == TeamSide.Neutral || c.IsInvulnerable)
                    continue;
                if (IsUnderEnemyTower(c.Position, 1f) && !AlliedCreepsUnderTower(c.Position))
                    continue;
                creeps++;
                float hit = HitDamage(c) * misjudge;
                if (c.Health <= hit && (lastHit == null || c.Health < lastHit.Health))
                    lastHit = c;
                else if (c.Health <= hit * 2.2f)
                    waitForLastHit = true;
                if (weakest == null || c.Health < weakest.Health)
                    weakest = c;
            }
            if (creeps == 0)
                return false;

            if (lastHit != null)
            {
                Attack(lastHit);
                return true;
            }

            // Пачка крипов — способностью по площади (если маны достаточно).
            if (creeps >= 3 && tuning.FarmsWithAbilities && unit.ManaFraction > 0.5f && TryCastOnCreeps(neutralsToo: false))
                return true;

            if (waitForLastHit && tuning.WaitsForLastHit)
            {
                // Не трогаем крипа, которого скоро можно будет добить, — стоим рядом.
                if (controller != null && controller.CurrentOrder == OrderType.AttackUnit)
                    Stop();
                return true;
            }
            Attack(weakest);
            return true;
        }

        /// <summary>Ломать вражескую постройку, когда под ней свои крипы и она не неуязвима.</summary>
        private bool PushStructure()
        {
            Unit best = null;
            float bestDistance = unit.AcquisitionRange + 6f;
            foreach (var pair in structures)
            {
                Unit s = pair.Key;
                if (s == null || !s.IsAlive || s.IsInvulnerable || s.Team == unit.Team)
                    continue;
                float d = CombatMath.EdgeDistance(unit, s);
                if (d > bestDistance)
                    continue;
                bool shoots = s.Kind == UnitKind.Tower;
                if (shoots && (!AlliedCreepsUnderTower(s.Position) || TowerTargets(s, unit)))
                    continue;
                best = s;
                bestDistance = d;
            }
            if (best == null)
                return false;
            Attack(best);
            return true;
        }

        /// <summary>Где стоять на линии: чуть позади самого дальнего своего крипа, иначе — за своей внешней башней.</summary>
        private Vector3 LaneSpot()
        {
            float progress;
            float allied = float.MinValue;
            foreach (Unit u in UnitRegistry.All)
            {
                if (u.Kind != UnitKind.Creep || u.Team != unit.Team || !u.IsAlive || !OnMyLane(u))
                    continue;
                allied = Mathf.Max(allied, Progress(u.Position));
            }

            if (allied > float.MinValue)
                progress = allied - LaneBehind;
            else
            {
                // Своих крипов нет — ждём у своей самой дальней башни на линии.
                float tower = 0f;
                foreach (var pair in structures)
                    if (pair.Key != null && pair.Key.IsAlive && pair.Value.team == unit.Team && pair.Value.lane == lane &&
                        pair.Key.Kind == UnitKind.Tower)
                        tower = Mathf.Max(tower, Progress(pair.Key.Position));
                progress = tower - 3f;
            }

            // Не заходить под вражескую башню, пока там нет своих крипов.
            foreach (var pair in structures)
            {
                Unit t = pair.Key;
                if (t == null || !t.IsAlive || t.Team == unit.Team || t.Kind != UnitKind.Tower)
                    continue;
                float tp = Progress(t.Position);
                if (CombatMath.FlatDistance(PointAtDistance(tp), t.Position) > 12f)
                    continue; // башня не на этой линии
                float safe = tp - t.AttackRange - t.Radius - 2f;
                if (progress > safe && !AlliedCreepsUnderTower(t.Position))
                    progress = safe;
            }
            progress = Mathf.Max(0f, progress);
            return PointAtDistance(progress);
        }

        private bool OnMyLane(Unit creep)
        {
            if (!creepAi.TryGetValue(creep, out CreepAI ai))
            {
                ai = creep.GetComponent<CreepAI>();
                creepAi[creep] = ai;
            }
            return ai != null && ai.Lane != null && ai.Lane.Lane == lane;
        }

        /// <summary>Вражеские крипы линий (без нейтралов) в радиусе; lanersOnly — только крипы своей линии.</summary>
        private int CountEnemyCreeps(Vector3 center, float radius, bool lanersOnly = false)
        {
            UnitRegistry.Query(center, radius, unit.Team, TeamFilter.Enemies, scratch2);
            int n = 0;
            foreach (Unit c in scratch2)
                if (c.Kind == UnitKind.Creep && c.Team != TeamSide.Neutral && (!lanersOnly || OnMyLane(c)))
                    n++;
            return n;
        }

        // ================= Башни =================

        private Unit DangerousTower()
        {
            foreach (var pair in structures)
            {
                Unit t = pair.Key;
                if (t == null || !t.IsAlive || t.Team == unit.Team || t.Kind != UnitKind.Tower)
                    continue;
                bool inRange = CombatMath.FlatDistance(unit.Position, t.Position) - unit.Radius <= t.AttackRange + t.Radius + 1.5f;
                if (!inRange)
                    continue;
                if (TowerTargets(t, unit) || !AlliedCreepsUnderTower(t.Position))
                    return t;
            }
            return null;
        }

        private bool IsUnderEnemyTower(Vector3 point, float margin)
        {
            foreach (var pair in structures)
            {
                Unit t = pair.Key;
                if (t != null && t.IsAlive && t.Team != unit.Team && t.Kind == UnitKind.Tower &&
                    CombatMath.FlatDistance(point, t.Position) <= t.AttackRange + t.Radius + margin)
                    return true;
            }
            return false;
        }

        /// <summary>Под башней (в радиусе её атаки) есть хотя бы два своих крипа — они примут выстрелы на себя.</summary>
        private bool AlliedCreepsUnderTower(Vector3 towerPosition)
        {
            int n = 0;
            foreach (Unit u in UnitRegistry.All)
                if (u.Kind == UnitKind.Creep && u.Team == unit.Team && u.IsAlive &&
                    CombatMath.FlatDistance(u.Position, towerPosition) <= 9f && ++n >= 2)
                    return true;
            return false;
        }

        private bool TowerShootingMe()
        {
            foreach (var pair in structures)
                if (pair.Key != null && pair.Key.IsAlive && pair.Key.Team != unit.Team && pair.Key.Kind == UnitKind.Tower &&
                    TowerTargets(pair.Key, unit))
                    return true;
            return false;
        }

        private static bool TowerTargets(Unit tower, Unit target) =>
            tower.TryGetComponent(out TowerAI ai) && ai.Target == target;

        // ================= Способности =================

        /// <summary>
        /// Способность по герою: сначала обездвиживание, затем замедление, затем урон; ультимейт — когда цель уже
        /// ранена или под него попадают несколько врагов; прыжок — только чтобы догнать. true — приказ отдан.
        /// </summary>
        private bool TryCastAt(Unit target, bool vsHero)
        {
            if (abilities == null || target == null)
                return false;
            if ((float)rng.NextDouble() > tuning.AbilityChance)
                return false;
            float distance = CombatMath.EdgeDistance(unit, target);

            castOrder.Clear();
            for (int i = 0; i < abilities.Count; i++)
                if (abilities.CanCast(i) == AbilityCastError.None && abilities[i].Definition != null &&
                    abilities[i].Definition.targeting != AbilityTargeting.Passive)
                    castOrder.Add(i);
            castOrder.Sort((a, b) => Priority(b, target).CompareTo(Priority(a, target)));

            foreach (int i in castOrder)
            {
                AbilitySlot slot = abilities[i];
                AbilityDefinition def = slot.Definition;
                BotAbilityInfo info = BotAbilityInfo.Of(def);
                if (def.isUltimate && (!vsHero || (target.HealthFraction > 0.7f && EnemiesNear(target.Position, def.AreaRadius(slot.Level) + 1f) < 2 &&
                                                   !(tuning.Commits && CanBurst(target)))))
                    continue;
                // Прыжок бережём для побега; в бою — только догнать убегающего.
                if (info.IsLeap && (distance <= unit.AttackRange + 2f || IsUnderEnemyTower(target.Position, 0f)))
                    continue;
                // И не прыгаем в гущу вражеской волны: там на нас набросятся крипы.
                if (info.IsLeap && CountEnemyCreeps(target.Position, 5f) >= 3 &&
                    !(unit.HealthFraction > 0.6f && target.HealthFraction < 0.25f))
                    continue;
                float area = def.AreaRadius(slot.Level);
                switch (def.targeting)
                {
                    case AbilityTargeting.UnitTarget:
                        if (def.targetTeam == TeamFilter.Allies)
                        {
                            // Усиление — на раненого союзника рядом или на себя.
                            Unit ally = WeakestAllyInRange(slot.CastRange + 1f) ?? unit;
                            if (vsHero && def.IsValidTarget(unit, ally) && distance <= unit.AttackRange + 4f)
                                return Cast(i, ally, ally.Position, def);
                        }
                        else if (def.IsValidTarget(unit, target) && distance <= slot.CastRange + 1f)
                            return Cast(i, target, target.Position, def);
                        break;
                    case AbilityTargeting.Point:
                        if (def.targetTeam == TeamFilter.Allies)
                            break;
                        if (distance <= slot.CastRange + 1f)
                            return Cast(i, target, LeadPoint(target, def.castPoint), def);
                        break;
                    case AbilityTargeting.Direction:
                        if (distance <= Mathf.Max(slot.CastRange, 6f))
                            return Cast(i, target, LeadPoint(target, def.castPoint), def);
                        break;
                    case AbilityTargeting.NoTarget:
                        if (area > 0f ? distance <= area * 0.9f : vsHero && distance <= unit.AttackRange + 3f)
                            return Cast(i, target, unit.Position, def);
                        break;
                }
            }
            return false;
        }

        private int Priority(int slot, Unit target)
        {
            BotAbilityInfo info = BotAbilityInfo.Of(abilities[slot].Definition);
            int p = 0;
            // Цель уже оглушена — сначала урон, обездвиживание оставим на потом.
            if (info.Disables) p += target.IsStunned ? 1 : 30;
            if (info.Slows) p += 10;
            p += Mathf.RoundToInt(info.Damage(abilities[slot].Level) / 20f);
            if (info.IsLeap) p -= 20;
            return p;
        }

        /// <summary>Упреждение: куда цель придёт за время каста (для снарядов и площадей).</summary>
        private static Vector3 LeadPoint(Unit target, float castPoint)
        {
            var agent = target.GetComponent<UnityEngine.AI.NavMeshAgent>();
            Vector3 velocity = agent != null && agent.enabled ? agent.velocity : Vector3.zero;
            return target.Position + CombatMath.Flat(velocity) * Mathf.Min(castPoint + 0.25f, 0.8f);
        }

        private int EnemiesNear(Vector3 center, float radius)
        {
            int n = 0;
            foreach (Unit e in fightEnemies)
                if (CombatMath.FlatDistance(center, e.Position) <= radius) n++;
            return n;
        }

        private Unit WeakestAllyInRange(float range)
        {
            Unit best = null;
            foreach (Unit a in fightAllies)
                if (a != unit && a.HealthFraction < 0.7f && CombatMath.EdgeDistance(unit, a) <= range &&
                    (best == null || a.HealthFraction < best.HealthFraction))
                    best = a;
            return best;
        }

        /// <summary>Убежать прыжком в сторону дома, если враг вплотную.</summary>
        private bool TryEscapeLeap(Vector3 towards)
        {
            if (abilities == null || NearestEnemyHero(unit.Position, 7f) == null)
                return false;
            for (int i = 0; i < abilities.Count; i++)
            {
                AbilitySlot slot = abilities[i];
                if (abilities.CanCast(i) != AbilityCastError.None || !BotAbilityInfo.Of(slot.Definition).IsLeap)
                    continue;
                Vector3 dir = CombatMath.Flat(towards - unit.Position);
                if (dir.sqrMagnitude < 1f)
                    return false;
                Vector3 point = unit.Position + dir.normalized * Mathf.Max(2f, slot.CastRange - 0.5f);
                return Cast(i, null, point, slot.Definition);
            }
            return false;
        }

        /// <summary>Способность по площади — в центр самой плотной пачки вражеских крипов рядом.</summary>
        private bool TryCastOnCreeps(bool neutralsToo)
        {
            Unit center = null;
            int bestCount = 0;
            int needed = neutralsToo ? 2 : 3;
            UnitRegistry.Query(unit.Position, 10f, unit.Team, TeamFilter.Enemies, scratch);
            foreach (Unit c in scratch)
            {
                if (c.Kind != UnitKind.Creep || (c.Team == TeamSide.Neutral && !neutralsToo))
                    continue;
                UnitRegistry.Query(c.Position, 3.5f, unit.Team, TeamFilter.Enemies, scratch2);
                int count = 0;
                foreach (Unit n in scratch2)
                    if (n.Kind == UnitKind.Creep && (n.Team != TeamSide.Neutral || neutralsToo)) count++;
                if (count > bestCount)
                {
                    bestCount = count;
                    center = c;
                }
            }
            if (center == null || bestCount < needed)
                return false;
            for (int i = 0; i < abilities.Count; i++)
            {
                if (abilities.CanCast(i) != AbilityCastError.None)
                    continue;
                AbilitySlot slot = abilities[i];
                AbilityDefinition def = slot.Definition;
                if (def == null || def.isUltimate || def.targetTeam == TeamFilter.Allies || BotAbilityInfo.Of(def).IsLeap)
                    continue;
                if (unit.Mana - slot.ManaCost < unit.MaxMana * 0.35f)
                    continue;
                float distance = CombatMath.EdgeDistance(unit, center);
                float area = def.AreaRadius(slot.Level);
                bool fits = def.targeting switch
                {
                    AbilityTargeting.Point => area >= 2f && distance <= slot.CastRange + 1f,
                    AbilityTargeting.Direction => distance <= Mathf.Max(slot.CastRange, 6f),
                    AbilityTargeting.NoTarget => area >= 2f && distance <= area * 0.8f,
                    _ => false
                };
                if (fits)
                    return Cast(i, center, center.Position, def);
            }
            return false;
        }

        private bool Cast(int slot, Unit target, Vector3 point, AbilityDefinition def)
        {
            bool ok = Execute(new PlayerCommand
            {
                Type = PlayerCommandType.Cast, Slot = slot, TargetId = target != null ? target.Id : 0, Point = point
            });
            if (ok)
            {
                castLockUntil = Time.time + def.castPoint + 1.2f;
                lastMove = new Vector3(float.NaN, 0f, float.NaN);
            }
            return ok;
        }

        private void LearnAbilities()
        {
            if (progression == null || abilities == null || progression.SkillPoints <= 0)
                return;
            // Ультимейт — как только можно, затем способности с уроном и контролем, остальные — поровну.
            int choice = -1;
            for (int i = 0; i < abilities.Count; i++)
                if (abilities[i].Definition != null && abilities[i].Definition.isUltimate && progression.CanLevelAbility(i))
                    choice = i;
            if (choice < 0)
            {
                float best = float.MinValue;
                for (int i = 0; i < abilities.Count; i++)
                {
                    if (!progression.CanLevelAbility(i))
                        continue;
                    BotAbilityInfo info = BotAbilityInfo.Of(abilities[i].Definition);
                    float score = -abilities[i].Level * 10f + (info.Damage(1) > 0f ? 3f : 0f) + (info.Disables ? 4f : 0f);
                    if (score > best)
                    {
                        best = score;
                        choice = i;
                    }
                }
            }
            if (choice >= 0)
                Execute(new PlayerCommand { Type = PlayerCommandType.LearnAbility, Slot = choice });
        }

        // ================= Отступление, лечение, свиток =================

        private void Retreat(Vector3 home)
        {
            // Прыжок прочь уже начат — не перебиваем его новым приказом: каждый повтор сбрасывал бы поворот и замах,
            // и герой так и стоял бы на месте под ударами.
            if (CastInProgress())
                return;
            int enemiesNear = fightEnemies.Count;
            // Враг вплотную — прыжком прочь.
            if (enemiesNear > 0 && TryEscapeLeap(home))
                return;
            // Свиток — если рядом нет врагов (иначе перебьют каст), иначе пешком.
            if (enemiesNear == 0 && teleport != null && teleport.Charges > 0 && teleport.CooldownRemaining <= 0f &&
                CombatMath.FlatDistance(unit.Position, home) > 40f &&
                Execute(new PlayerCommand { Type = PlayerCommandType.Teleport, Point = unit.Position, Flag = true }))
                return;
            MoveTo(home);
        }

        private bool CastInProgress() =>
            controller != null && (controller.IsCasting || controller.CurrentOrder == OrderType.Cast) && Time.time < castLockUntil;

        private bool TryTeleportTo(Vector3 point)
        {
            if (teleport == null || teleport.Charges <= 1 || teleport.CooldownRemaining > 0f)
                return false;
            if (teleport.UseError() != null)
                return false;
            return Execute(new PlayerCommand { Type = PlayerCommandType.Teleport, Point = point, Flag = false });
        }

        private void UseConsumables()
        {
            if (inventory == null || inventory.IsRestoring)
                return;
            bool needHealth = unit.HealthFraction < 0.55f;
            bool needMana = unit.ManaFraction < 0.25f;
            if (!needHealth && !needMana)
                return;
            for (int i = 0; i < HeroInventory.SlotCount; i++)
            {
                ItemData item = inventory[i].Item;
                if (item == null || !item.IsConsumable || item.teleportScroll)
                    continue;
                if ((needHealth && item.restoreHealth > 0f) || (needMana && item.restoreMana > 0f))
                {
                    if (inventory.UseError(i) == null)
                        Execute(new PlayerCommand { Type = PlayerCommandType.UseItem, Slot = i });
                    return;
                }
            }
        }

        // ================= Магазин =================

        private string[] Build()
        {
            HeroRole role = hero != null && hero.Definition != null ? hero.Definition.role : HeroRole.Carry;
            return role switch
            {
                HeroRole.Tank => TankBuild,
                HeroRole.Support => SupportBuild,
                _ => CarryBuild
            };
        }

        /// <summary>Следующий предмет списка, которого ещё нет (null — список собран).</summary>
        private ItemData NextItem()
        {
            if (inventory == null || inventory.Settings == null)
                return null;
            foreach (string id in Build())
            {
                ItemData item = inventory.Settings.FindItem(id);
                if (item != null && !Owns(item))
                    return item;
            }
            return null;
        }

        private bool Owns(ItemData item)
        {
            for (int i = 0; i < HeroInventory.SlotCount; i++)
                if (inventory[i].Item == item)
                    return true;
            return false;
        }

        /// <summary>Накопилось золото на следующий предмет — пора домой (если есть свиток и здоровье уже просело).</summary>
        private bool WantsToShop()
        {
            ItemData next = NextItem();
            if (next == null || progression == null || progression.Gold < next.cost + 150 || !inventory.HasFreeSlot(next))
                return false;
            return unit.HealthFraction < 0.65f && teleport != null && teleport.Charges > 0 && teleport.CooldownRemaining <= 0f;
        }

        private void Shop()
        {
            if (inventory == null || progression == null || !inventory.InShopRange)
                return;
            EconomySettings settings = inventory.Settings;
            if (settings == null)
                return;

            ItemData scroll = settings.FindItem(EconomySettings.TeleportScrollId);
            ItemData heal = settings.FindItem("healing_draught");
            if (!openingBought)
            {
                openingBought = true;
                if (heal != null && progression.Gold >= heal.cost + 200) Buy(heal);
            }
            if (scroll != null && teleport != null && teleport.Charges < 2 && progression.Gold >= scroll.cost)
                Buy(scroll);

            for (int guard = 0; guard < 4; guard++)
            {
                ItemData next = NextItem();
                if (next == null || progression.Gold < next.cost || inventory.BuyError(next) != null)
                    break;
                if (!Buy(next))
                    break;
            }
            if (heal != null && unit.IsAlive && !Owns(heal) && progression.Gold >= heal.cost + 400)
                Buy(heal);
        }

        private bool Buy(ItemData item) =>
            inventory.BuyError(item) == null &&
            Execute(new PlayerCommand { Type = PlayerCommandType.BuyItem, ItemId = item.id });

        // ================= Приказы =================

        private bool Execute(PlayerCommand command)
        {
            command.PlayerId = player.Id;
            return PlayerCommandExecutor.Execute(command);
        }

        private void Attack(Unit target)
        {
            if (target == null || controller == null)
                return;
            if (controller.CurrentOrder == OrderType.AttackUnit && controller.AttackTarget == target)
                return;
            lastMove = new Vector3(float.NaN, 0f, float.NaN);
            Execute(new PlayerCommand { Type = PlayerCommandType.Attack, TargetId = target.Id });
        }

        private void MoveTo(Vector3 point)
        {
            if (controller == null)
                return;
            bool sameOrder = controller.CurrentOrder == OrderType.Move && !float.IsNaN(lastMove.x) &&
                             CombatMath.FlatDistance(lastMove, point) < 1.5f;
            if (sameOrder)
                return;
            // Уже на месте — не дёргаемся.
            if (controller.CurrentOrder == OrderType.Idle && CombatMath.FlatDistance(unit.Position, point) < 1.5f)
                return;
            lastMove = point;
            Execute(new PlayerCommand { Type = PlayerCommandType.Move, Point = point });
        }

        private void AttackMoveTo(Vector3 point)
        {
            if (controller == null || controller.CurrentOrder == OrderType.AttackMove)
                return;
            Execute(new PlayerCommand { Type = PlayerCommandType.AttackMove, Point = point });
        }

        private void Stop()
        {
            lastMove = new Vector3(float.NaN, 0f, float.NaN);
            Execute(new PlayerCommand { Type = PlayerCommandType.Stop });
        }

        private void Hold()
        {
            if (controller != null && controller.CurrentOrder != OrderType.Idle && controller.CurrentOrder != OrderType.Hold)
                Stop();
        }

        // ================= Геометрия =================

        private float HitDamage(Unit target) =>
            unit.AverageDamage * CombatMath.ArmorMultiplier(target.Armor) * 0.95f;

        private Vector3 Fountain(MatchManager match)
        {
            if (fountain.HasValue)
                return fountain.Value;
            Transform spawn = match != null ? match.GetHeroSpawn(unit.Team) : null;
            return spawn != null ? spawn.position : unit.Position;
        }

        private Vector3 EnemyBase(MatchManager match)
        {
            Transform spawn = match != null ? match.GetHeroSpawn(CombatMath.Opponent(unit.Team)) : null;
            return spawn != null ? spawn.position : unit.Position;
        }

        /// <summary>Сколько метров вдоль линии (от своей базы) до ближайшей к точке точки линии.</summary>
        private float Progress(Vector3 position)
        {
            if (path.Count < 2)
                return 0f;
            float best = float.MaxValue, result = 0f;
            Vector2 p = new Vector2(position.x, position.z);
            for (int i = 0; i < path.Count - 1; i++)
            {
                Vector2 a = new Vector2(path[i].x, path[i].z);
                Vector2 b = new Vector2(path[i + 1].x, path[i + 1].z);
                Vector2 ab = b - a;
                float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-4f));
                float d = (a + ab * t - p).sqrMagnitude;
                if (d < best)
                {
                    best = d;
                    result = pathDistance[i] + ab.magnitude * t;
                }
            }
            return result;
        }

        /// <summary>Точка линии на расстоянии distance метров от своей базы.</summary>
        private Vector3 PointAtDistance(float distance)
        {
            if (path.Count == 0)
                return unit.Position;
            if (distance <= 0f)
                return path[0];
            for (int i = 0; i < path.Count - 1; i++)
            {
                if (distance > pathDistance[i + 1])
                    continue;
                float span = Mathf.Max(pathDistance[i + 1] - pathDistance[i], 1e-4f);
                return Vector3.Lerp(path[i], path[i + 1], (distance - pathDistance[i]) / span);
            }
            return path[path.Count - 1];
        }
    }
}
