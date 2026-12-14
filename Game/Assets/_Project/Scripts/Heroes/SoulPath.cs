using System;
using System.Collections.Generic;
using LastStand.Bots;
using LastStand.CameraControl;
using LastStand.Core;
using LastStand.Map;
using LastStand.Match;
using LastStand.Units;
using LastStand.Vision;
using UnityEngine;
using UnityEngine.AI;

namespace LastStand.Heroes
{
    /// <summary>Что сейчас с душой героя (для HUD): нет души, идёт к святилищу, дошла, убита.</summary>
    public enum SoulState
    {
        None = 0,
        Wandering = 1,
        Blessed = 2,
        Destroyed = 3
    }

    /// <summary>
    /// «Путь души». Когда герой погибает, через SoulPathSettings.spawnDelay на месте смерти появляется его душа —
    /// медленный юнит (UnitKind.Soul), которым игрок управляет вместо героя. Душа дошла до святилища в лесу —
    /// оставшееся время возрождения сокращается на долю полного (30 %). Вражеские герои видят душу (туман войны)
    /// и могут убить её атаками и способностями — тогда обычное возрождение. Крипы, башни и нейтралы душу не трогают.
    /// В фазе Last Stand время возрождения больше, поэтому и святилище экономит больше.
    ///
    /// Сервер (или одиночная игра) решает всё: создаёт душу, исполняет её приказы, проверяет святилища.
    /// Клиент создаёт копию души по событию сервера (NetMatchSync) и узнаёт о святилище событием SoulShrine.
    /// Боты ведут свою душу к ближайшему святилищу сами.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SoulPath : MonoBehaviour
    {
        public static SoulPath Instance { get; private set; }

        /// <summary>Появилась душа героя (герой, душа). И у сервера, и у клиента.</summary>
        public static event Action<Unit, Unit> SoulAppeared;
        /// <summary>Душа дошла до святилища: герой, святилище, сколько секунд сэкономлено, сколько осталось.</summary>
        public static event Action<Unit, Vector3, float, float> ShrineReached;
        /// <summary>Душу героя убили (герой, убийца).</summary>
        public static event Action<Unit, Unit> SoulDestroyed;

        private static readonly Dictionary<Unit, HeroSoul> souls = new Dictionary<Unit, HeroSoul>();
        private static readonly Dictionary<Unit, SoulState> states = new Dictionary<Unit, SoulState>();
        private static readonly List<Vector3> shrines = new List<Vector3>(4);
        private static Material glowMaterial;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
            SoulAppeared = null;
            ShrineReached = null;
            SoulDestroyed = null;
            souls.Clear();
            states.Clear();
            shrines.Clear();
            glowMaterial = null;
        }

        private struct Pending
        {
            public Unit Hero;
            public float At;
        }

        private readonly List<Pending> pending = new List<Pending>(8);
        private SoulPathSettings settings;
        private GameObject deathVfx;
        private bool authority;
        private Transform root;

        public SoulPathSettings Settings => settings;
        /// <summary>Центры святилищ на карте.</summary>
        public static IReadOnlyList<Vector3> Shrines => shrines;

        /// <summary>
        /// Запуск механики. authority — этот процесс ведёт матч (одиночная игра или хост): создаёт души и решает
        /// исход; иначе только показывает души, которые присылает сервер.
        /// </summary>
        public void Initialize(SoulPathSettings soulSettings, GameObject unitDeathVfx, bool isAuthority)
        {
            settings = soulSettings ?? new SoulPathSettings();
            deathVfx = unitDeathVfx;
            authority = isAuthority;
            Instance = this;

            shrines.Clear();
            foreach (MapStructure s in FindObjectsByType<MapStructure>())
                if (s.Type == StructureType.Shrine)
                    shrines.Add(s.transform.position);
            if (shrines.Count == 0)
                Debug.LogWarning("[SoulPath] На карте нет святилищ (MapStructure Shrine) — души не появляются.");

            Unit.AnyDied -= OnAnyDied;
            Unit.AnyRevived -= OnAnyRevived;
            if (authority)
                Unit.AnyDied += OnAnyDied;
            Unit.AnyRevived += OnAnyRevived;
        }

        private void OnDestroy()
        {
            Unit.AnyDied -= OnAnyDied;
            Unit.AnyRevived -= OnAnyRevived;
            if (Instance == this)
                Instance = null;
        }

        // =====================================================================
        // Запросы (HUD, боты, сеть)
        // =====================================================================

        /// <summary>Живая душа героя или null.</summary>
        public static HeroSoul SoulOf(Unit hero) =>
            hero != null && souls.TryGetValue(hero, out HeroSoul s) && s != null && s.Unit != null && s.Unit.IsAlive ? s : null;

        public static SoulState StateOf(Unit hero) =>
            hero != null && states.TryGetValue(hero, out SoulState s) ? s : SoulState.None;

        /// <summary>Ближайшее к точке святилище (false — святилищ нет).</summary>
        public static bool TryNearestShrine(Vector3 from, out Vector3 shrine)
        {
            shrine = default;
            float best = float.MaxValue;
            for (int i = 0; i < shrines.Count; i++)
            {
                float d = CombatMath.FlatDistance(from, shrines[i]);
                if (d < best)
                {
                    best = d;
                    shrine = shrines[i];
                }
            }
            return shrines.Count > 0;
        }

        /// <summary>
        /// Приказ участника, чей герой мёртв, — его душе (идти, атака-движение как идти, стоп).
        /// false — души нет или приказ не для неё (покупки и прочее идут герою как обычно).
        /// </summary>
        public static bool TryCommand(Unit hero, in PlayerCommand c)
        {
            HeroSoul soul = SoulOf(hero);
            if (soul == null || soul.Unit.IsReplica)
                return false;
            switch (c.Type)
            {
                case PlayerCommandType.Move:
                case PlayerCommandType.AttackMove:
                    soul.MoveTo(c.Point);
                    return true;
                case PlayerCommandType.Attack:
                {
                    // Душа не бьёт — просто идёт туда, где цель.
                    Unit target = UnitRegistry.Find(c.TargetId);
                    if (target != null) soul.MoveTo(target.Position);
                    return true;
                }
                case PlayerCommandType.Stop:
                case PlayerCommandType.Hold:
                    soul.Stop();
                    return true;
            }
            return false;
        }

        // =====================================================================
        // Сервер: появление души, святилища
        // =====================================================================

        private void OnAnyDied(Unit unit, Unit killer)
        {
            if (unit == null || !unit.IsHero || unit.IsReplica || settings == null || !settings.enabled || shrines.Count == 0)
                return;
            pending.Add(new Pending { Hero = unit, At = Time.time + settings.spawnDelay });
        }

        private void OnAnyRevived(Unit unit)
        {
            if (unit == null || !unit.IsHero)
                return;
            states.Remove(unit);
            for (int i = pending.Count - 1; i >= 0; i--)
                if (pending[i].Hero == unit)
                    pending.RemoveAt(i);
            // Герой вернулся раньше, чем душа дошла (или её не успели убить) — душа исчезает.
            if (authority && souls.TryGetValue(unit, out HeroSoul soul) && soul != null && !soul.Unit.IsReplica)
                soul.Dissolve();
        }

        private void Update()
        {
            if (!authority || pending.Count == 0)
                return;
            for (int i = pending.Count - 1; i >= 0; i--)
            {
                Pending p = pending[i];
                if (p.Hero == null || p.Hero.IsAlive)
                {
                    pending.RemoveAt(i);
                    continue;
                }
                if (Time.time < p.At)
                    continue;
                pending.RemoveAt(i);
                TrySpawn(p.Hero);
            }
        }

        private void TrySpawn(Unit heroUnit)
        {
            MatchManager match = MatchManager.Instance;
            if (match != null && match.Phase == MatchPhase.Ended)
                return;
            var hero = heroUnit.GetComponent<Hero>();
            if (hero == null || !hero.IsRespawning || hero.RespawnRemaining < settings.minRespawnForSoul)
                return;
            if (SoulOf(heroUnit) != null)
                return;
            if (root == null)
                root = new GameObject("--- Souls ---").transform;
            CreateSoul(settings, heroUnit, heroUnit.Position, root, deathVfx);
        }

        /// <summary>Сервер: душа проверяет святилища и (если героем играет бот) сама идёт к ближайшему.</summary>
        internal void Tick(HeroSoul soul)
        {
            Vector3 p = soul.Unit.Position;
            for (int i = 0; i < shrines.Count; i++)
            {
                if (CombatMath.FlatDistance(p, shrines[i]) > settings.shrineRadius)
                    continue;
                Reach(soul, shrines[i]);
                return;
            }

            if (soul.ThinkDue() && soul.Owner.TryGetComponent(out BotBrain brain) && brain.enabled &&
                !soul.Motor.HasDestination && TryNearestShrine(p, out Vector3 target))
                soul.MoveTo(target);
        }

        private void Reach(HeroSoul soul, Vector3 shrine)
        {
            Unit heroUnit = soul.Owner;
            var hero = heroUnit.GetComponent<Hero>();
            if (hero == null || !hero.IsRespawning)
            {
                soul.Dissolve();
                return;
            }
            float before = hero.RespawnRemaining;
            float after = Mathf.Max(Mathf.Min(settings.minRespawnLeft, before), before - hero.RespawnTotal * settings.respawnReduction);
            hero.ShortenRespawn(after);
            states[heroUnit] = SoulState.Blessed;
            PlayBlessing(heroUnit, shrine);
            ShrineReached?.Invoke(heroUnit, shrine, before - after, hero.RespawnRemaining);
            soul.Dissolve();
        }

        /// <summary>Клиент: сервер сообщил, что душа героя дошла до святилища.</summary>
        public static void ApplyRemoteShrine(Unit heroUnit, Vector3 shrine, float saved, float remaining)
        {
            if (heroUnit == null)
                return;
            if (heroUnit.TryGetComponent(out Hero hero))
                hero.ShortenRespawn(remaining);
            states[heroUnit] = SoulState.Blessed;
            PlayBlessing(heroUnit, shrine);
            ShrineReached?.Invoke(heroUnit, shrine, saved, remaining);
        }

        // =====================================================================
        // Душа: регистрация (HeroSoul)
        // =====================================================================

        internal static void Register(HeroSoul soul)
        {
            if (soul.Owner == null)
                return;
            souls[soul.Owner] = soul;
            states[soul.Owner] = SoulState.Wandering;
            if (IsLocalHero(soul.Owner))
                SetCameraTarget(soul.transform);
            SoulAppeared?.Invoke(soul.Owner, soul.Unit);
        }

        internal static void Unregister(HeroSoul soul)
        {
            if (soul.Owner == null || !souls.TryGetValue(soul.Owner, out HeroSoul known) || known != soul)
                return;
            souls.Remove(soul.Owner);
            if (IsLocalHero(soul.Owner))
                SetCameraTarget(soul.Owner.transform);
        }

        internal static void NotifyKilled(HeroSoul soul, Unit killer)
        {
            if (soul.Owner == null)
                return;
            states[soul.Owner] = SoulState.Destroyed;
            SoulDestroyed?.Invoke(soul.Owner, killer);
        }

        private static bool IsLocalHero(Unit hero)
        {
            MatchManager match = MatchManager.Instance;
            return match != null && hero != null && match.LocalHero == hero;
        }

        /// <summary>Камера (клавиша центрирования) следит за душой, пока она есть, потом снова за героем.</summary>
        private static void SetCameraTarget(Transform target)
        {
            var cam = FindAnyObjectByType<MobaCameraController>();
            if (cam != null && target != null)
                cam.FollowTarget = target;
        }

        // =====================================================================
        // Создание души (сервер и копия у клиента)
        // =====================================================================

        /// <summary>
        /// Создать юнит-душу героя в точке. Общий код для сервера и для копии у клиента
        /// (копию затем делает MatchBootstrap.MakeUnitReplica).
        /// </summary>
        public static Unit CreateSoul(SoulPathSettings s, Unit hero, Vector3 position, Transform parent, GameObject deathVfx)
        {
            if (hero == null)
                return null;
            s ??= new SoulPathSettings();
            if (NavMesh.SamplePosition(position, out NavMeshHit hit, 6f, NavMesh.AllAreas))
                position = hit.position;

            var go = new GameObject($"Soul of {hero.DisplayName}");
            go.SetActive(false);
            if (parent != null)
                go.transform.SetParent(parent, false);
            go.transform.SetPositionAndRotation(position, Quaternion.Euler(0f, hero.transform.eulerAngles.y, 0f));

            var agent = go.AddComponent<NavMeshAgent>();
            agent.radius = 0.3f;
            agent.height = 1.8f;
            agent.acceleration = 30f;
            // Душа никого не толкает и не обходит: она бесплотна.
            agent.obstacleAvoidanceType = ObstacleAvoidanceType.NoObstacleAvoidance;
            agent.avoidancePriority = 99;

            int level = hero.TryGetComponent(out Hero h) ? h.Level : 1;
            var stats = new UnitStats
            {
                maxHealth = s.baseHealth + s.healthPerLevel * Mathf.Max(0, level - 1),
                healthRegen = 0f,
                maxMana = 0f,
                armor = s.armor,
                magicResist = 0f,
                damageMin = 0f,
                damageMax = 0f,
                attackRange = 0f,
                moveSpeed = s.moveSpeed,
                turnRate = 720f,
                acquisitionRange = 0f,
                visionRange = s.visionRange,
                goldBounty = 0,
                goldBountyMax = 0,
                xpBounty = 0
            };
            var unit = go.AddComponent<Unit>();
            unit.Setup("Soul of " + hero.DisplayName, UnitKind.Soul, hero.Team, stats, 0.4f, 2.3f);
            go.AddComponent<UnitMotor>();
            var death = go.AddComponent<UnitDeathHandler>();
            death.DestroyDelay = 0.4f;
            death.DeathVfx = deathVfx;

            Transform visual = BuildVisual(go.transform, hero.Team, out Renderer core, out Light glow);
            var soul = go.AddComponent<HeroSoul>();
            soul.Setup(hero, visual, core, glow);
            go.SetActive(true);
            return unit;
        }

        private static readonly Color SoulGlow = new Color(0.55f, 0.95f, 1f);

        private static Transform BuildVisual(Transform parent, TeamSide team, out Renderer coreRenderer, out Light glow)
        {
            var visual = new GameObject("Visual").transform;
            visual.SetParent(parent, false);
            visual.localPosition = new Vector3(0f, 1.15f, 0f);

            GameObject core = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            // Коллайдер не нужен: иначе он перехватывал бы клики по земле.
            DestroyImmediate(core.GetComponent<Collider>());
            core.name = "Core";
            core.transform.SetParent(visual, false);
            core.transform.localScale = Vector3.one * 0.55f;
            coreRenderer = core.GetComponent<Renderer>();
            Material material = GlowMaterial();
            coreRenderer.sharedMaterial = material;
            coreRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            coreRenderer.receiveShadows = false;

            var trail = core.AddComponent<TrailRenderer>();
            trail.sharedMaterial = material;
            trail.time = 0.7f;
            trail.minVertexDistance = 0.1f;
            trail.widthMultiplier = 0.45f;
            trail.widthCurve = AnimationCurve.Linear(0f, 1f, 1f, 0f);
            trail.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            trail.receiveShadows = false;

            Color teamColor = team == TeamSide.Dusk ? new Color(0.74f, 0.45f, 1f) : new Color(1f, 0.76f, 0.38f);
            glow = visual.gameObject.AddComponent<Light>();
            glow.type = LightType.Point;
            glow.range = 5f;
            glow.intensity = 2f;
            glow.color = Color.Lerp(SoulGlow, teamColor, 0.35f);
            glow.shadows = LightShadows.None;
            return visual;
        }

        /// <summary>Светящийся материал святилищ (тот же вид), иначе — простой неосвещённый.</summary>
        private static Material GlowMaterial()
        {
            if (glowMaterial != null)
                return glowMaterial;
            foreach (MapStructure s in FindObjectsByType<MapStructure>())
            {
                if (s.Type != StructureType.Shrine)
                    continue;
                foreach (Renderer r in s.GetComponentsInChildren<Renderer>(true))
                    foreach (Material m in r.sharedMaterials)
                        if (m != null && m.name.IndexOf("Glow", StringComparison.OrdinalIgnoreCase) >= 0)
                            return glowMaterial = m;
            }
            Shader shader = Shader.Find("Universal Render Pipeline/Unlit");
            if (shader == null) shader = Shader.Find("Sprites/Default");
            glowMaterial = new Material(shader) { name = "Soul_Glow" };
            if (glowMaterial.HasProperty("_BaseColor")) glowMaterial.SetColor("_BaseColor", SoulGlow);
            glowMaterial.color = SoulGlow;
            return glowMaterial;
        }

        /// <summary>Вспышка у святилища — если её видит команда игрока за этим компьютером.</summary>
        private static void PlayBlessing(Unit hero, Vector3 shrine)
        {
            MatchManager match = MatchManager.Instance;
            FogOfWar fog = FogOfWar.Instance;
            if (match != null && hero.Team != match.LocalTeam && fog != null && fog.IsActive && !fog.IsVisible(match.LocalTeam, shrine))
                return;
            var go = new GameObject("Soul Blessing");
            go.transform.position = shrine + Vector3.up * 3f;
            var light = go.AddComponent<Light>();
            light.type = LightType.Point;
            light.color = SoulGlow;
            light.range = 14f;
            light.intensity = 0f;
            light.shadows = LightShadows.None;
            go.AddComponent<SoulBlessingFlash>();
        }
    }
}
