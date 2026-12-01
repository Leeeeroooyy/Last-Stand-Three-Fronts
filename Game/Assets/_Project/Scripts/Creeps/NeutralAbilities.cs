using System;
using System.Collections.Generic;
using LastStand.Abilities;
using LastStand.Core;
using LastStand.Units;
using UnityEngine;

namespace LastStand.Creeps
{
    /// <summary>Виды способностей лесных крипов (как у нейтралов Dota — простые и читаемые).</summary>
    public enum NeutralAbilityKind
    {
        /// <summary>Удар по земле: после короткого замаха — урон и эффект (оглушение) врагам вокруг.</summary>
        Stomp,
        /// <summary>Лечит самого раненого союзника лагеря.</summary>
        HealAlly,
        /// <summary>Каждая атака накладывает эффект на цель (замедление).</summary>
        StrikeEffect,
        /// <summary>Пока лагерь в бою — периодический эффект врагам вокруг (горение).</summary>
        CombatAura,
        /// <summary>Постоянная прибавка скорости атаки союзникам лагеря рядом.</summary>
        AttackSpeedAura,
        /// <summary>При смерти — урон и эффект врагам вокруг.</summary>
        DeathBurst
    }

    /// <summary>Способность лесного крипа. Числа и эффекты задаются в NeutralSettings (MatchConfig).</summary>
    [Serializable]
    public sealed class NeutralAbility
    {
        public string name = "Ability";
        public NeutralAbilityKind kind;
        [Tooltip("Перезарядка, с (для Stomp и HealAlly).")]
        public float cooldown = 10f;
        [Tooltip("Радиус действия, м.")]
        public float radius = 3f;
        [Tooltip("Урон (Stomp, DeathBurst), лечение (HealAlly) или прибавка скорости атаки (AttackSpeedAura).")]
        public float amount;
        public DamageType damageType = DamageType.Magical;
        [Tooltip("Замах перед ударом/лечением, с.")]
        public float castTime = 0.6f;
        [Tooltip("Лечить союзника, если у него меньше этой доли здоровья.")]
        [Range(0.1f, 1f)] public float healBelow = 0.75f;
        [Tooltip("Эффект на цели: оглушение, замедление, горение.")]
        public StatusEffectData status;
        [Tooltip("Эффект в точке срабатывания.")]
        public GameObject vfx;
        [Tooltip("Масштаб эффекта.")]
        public float vfxScale = 1f;
        [Tooltip("Подсветка замаха под крипом (необязательно).")]
        public GameObject telegraphVfx;
        public float telegraphScale = 1f;
    }

    /// <summary>
    /// Исполняет способности лесного крипа. Активные (Stomp, HealAlly) — только в бою, с замахом,
    /// на время которого ИИ крипа стоит. Пассивные — по событиям атаки и смерти.
    /// </summary>
    [RequireComponent(typeof(Unit))]
    [DisallowMultipleComponent]
    public sealed class NeutralAbilities : MonoBehaviour
    {
        /// <summary>Прибавка скорости атаки от ауры (один объект на ауру, подключается к союзникам рядом).</summary>
        private sealed class AttackSpeedSource : IUnitStatSource
        {
            public float Amount;
            public void AddStats(ref UnitStatBonus bonus) => bonus.attackSpeed += Amount;
        }

        private static readonly List<Unit> buffer = new List<Unit>(16);

        private Unit unit;
        private UnitMotor motor;
        private UnitAttack attack;
        private UnitAnimator animator;
        private NeutralCreepAI ai;
        private NeutralCamp camp;
        private NeutralAbility[] abilities = Array.Empty<NeutralAbility>();
        private float[] readyAt = Array.Empty<float>();
        private readonly Dictionary<NeutralAbility, AttackSpeedSource> auraSources = new Dictionary<NeutralAbility, AttackSpeedSource>();
        private readonly Dictionary<NeutralAbility, List<Unit>> auraTargets = new Dictionary<NeutralAbility, List<Unit>>();

        private NeutralAbility casting;
        private float castEnd;
        private Unit castTarget;
        private GameObject telegraph;
        private float nextAuraTick;
        private bool wasInCombat;

        /// <summary>Первое применение после начала боя — не раньше чем через столько секунд (успеть среагировать).</summary>
        private const float FirstCastDelay = 1.8f;

        public bool IsCasting => casting != null;

        private void Awake()
        {
            unit = GetComponent<Unit>();
            motor = GetComponent<UnitMotor>();
            attack = GetComponent<UnitAttack>();
            animator = GetComponentInChildren<UnitAnimator>();
            ai = GetComponent<NeutralCreepAI>();
        }

        public void Setup(NeutralCamp ownerCamp, NeutralAbility[] list)
        {
            camp = ownerCamp;
            abilities = list ?? Array.Empty<NeutralAbility>();
            readyAt = new float[abilities.Length];
            // Задержку первого применения в бою задаёт FirstCastDelay (см. Update).
            if (ai == null) ai = GetComponent<NeutralCreepAI>();
        }

        private void OnEnable()
        {
            Unit.AnyDamaged += OnAnyDamaged;
            if (unit != null) unit.Died += OnDied;
        }

        private void OnDisable()
        {
            Unit.AnyDamaged -= OnAnyDamaged;
            if (unit != null) unit.Died -= OnDied;
            CancelCast();
            ReleaseAuras();
        }

        private bool InCombat => ai != null && ai.Target != null;

        // ---------- Пассивные ----------

        private void OnAnyDamaged(Unit victim, DamageInfo info, float amount)
        {
            if (info.Source != unit || !info.IsAttack || victim == null || !victim.IsAlive)
                return;
            foreach (NeutralAbility a in abilities)
            {
                if (a.kind != NeutralAbilityKind.StrikeEffect || a.status == null || a.status.IsEmpty)
                    continue;
                victim.AddStatus(a.status, unit);
                if (a.vfx != null)
                    VfxPool.Spawn(a.vfx, victim.HitPosition, Quaternion.identity, a.vfxScale);
            }
        }

        private void OnDied(Unit self, Unit killer)
        {
            CancelCast();
            ReleaseAuras();
            foreach (NeutralAbility a in abilities)
            {
                if (a.kind != NeutralAbilityKind.DeathBurst)
                    continue;
                Vector3 center = unit.Position;
                AbilityEffects.DamageArea(unit, center, a.radius, a.amount, a.damageType, Element.None,
                    TeamFilter.Enemies, a.status);
                if (a.vfx != null)
                    VfxPool.Spawn(a.vfx, AbilityEffects.OnGround(center) + Vector3.up * 0.3f, Quaternion.identity, a.vfxScale);
            }
        }

        // ---------- Активные и ауры ----------

        private void Update()
        {
            if (unit == null || !unit.IsAlive)
                return;

            if (casting != null)
            {
                if (unit.IsStunned || !InCombat)
                {
                    CancelCast();
                    return;
                }
                if (castTarget != null)
                    motor.FaceTowards(castTarget.Position);
                if (Time.time >= castEnd)
                    Release();
                return;
            }

            if (Time.time >= nextAuraTick)
            {
                nextAuraTick = Time.time + 0.5f;
                TickAuras();
            }

            bool inCombat = InCombat;
            if (inCombat && !wasInCombat)
                for (int i = 0; i < readyAt.Length; i++)
                    readyAt[i] = Mathf.Max(readyAt[i], Time.time + FirstCastDelay);
            wasInCombat = inCombat;

            if (!inCombat || unit.IsStunned || unit.IsSilenced || attack.IsWindingUp)
                return;

            for (int i = 0; i < abilities.Length; i++)
            {
                NeutralAbility a = abilities[i];
                if (Time.time < readyAt[i])
                    continue;
                Unit target = a.kind switch
                {
                    NeutralAbilityKind.Stomp => StompTarget(a),
                    NeutralAbilityKind.HealAlly => HealTarget(a),
                    _ => null
                };
                if (target == null)
                    continue;
                readyAt[i] = Time.time + a.cooldown;
                BeginCast(a, target);
                return;
            }
        }

        private Unit StompTarget(NeutralAbility a)
        {
            UnitRegistry.Query(unit.Position, a.radius * 0.85f, unit.Team, TeamFilter.Enemies, buffer, includeStructures: false);
            return buffer.Count > 0 ? buffer[0] : null;
        }

        private Unit HealTarget(NeutralAbility a)
        {
            Unit best = null;
            if (camp == null)
                return unit.HealthFraction < a.healBelow ? unit : null;
            foreach (Unit m in camp.Members)
            {
                if (m == null || !m.IsAlive || m.HealthFraction >= a.healBelow)
                    continue;
                if (CombatMath.FlatDistance(m.Position, unit.Position) > a.radius)
                    continue;
                if (best == null || m.HealthFraction < best.HealthFraction)
                    best = m;
            }
            return best;
        }

        private void BeginCast(NeutralAbility a, Unit target)
        {
            casting = a;
            castTarget = target;
            castEnd = Time.time + a.castTime;
            attack.Cancel();
            motor.Stop();
            ai?.Hold(a.castTime);
            if (animator != null)
                animator.PlayCast(a.castTime);
            if (a.telegraphVfx != null)
            {
                telegraph = VfxPool.Spawn(a.telegraphVfx, AbilityEffects.OnGround(unit.Position) + Vector3.up * 0.05f,
                    Quaternion.identity, a.telegraphScale);
            }
        }

        private void Release()
        {
            NeutralAbility a = casting;
            Unit target = castTarget;
            CancelCast();
            switch (a.kind)
            {
                case NeutralAbilityKind.Stomp:
                    AbilityEffects.DamageArea(unit, unit.Position, a.radius, a.amount, a.damageType, Element.None,
                        TeamFilter.Enemies, a.status);
                    if (a.vfx != null)
                        VfxPool.Spawn(a.vfx, AbilityEffects.OnGround(unit.Position) + Vector3.up * 0.1f, Quaternion.identity, a.vfxScale);
                    break;
                case NeutralAbilityKind.HealAlly:
                    if (target != null && target.IsAlive)
                    {
                        target.Heal(a.amount);
                        if (a.vfx != null)
                            VfxPool.Spawn(a.vfx, AbilityEffects.OnGround(target.Position) + Vector3.up * 0.1f, Quaternion.identity, a.vfxScale);
                    }
                    break;
            }
        }

        private void CancelCast()
        {
            casting = null;
            castTarget = null;
            if (telegraph != null)
                VfxPool.Release(telegraph);
            telegraph = null;
        }

        private void TickAuras()
        {
            foreach (NeutralAbility a in abilities)
            {
                switch (a.kind)
                {
                    case NeutralAbilityKind.CombatAura:
                        if (!InCombat || a.status == null || a.status.IsEmpty)
                            break;
                        // Эффект короткий (около секунды) и обновляется каждые полсекунды, пока враг рядом.
                        AbilityEffects.DamageArea(unit, unit.Position, a.radius, 0f, a.damageType, Element.None,
                            TeamFilter.Enemies, a.status);
                        break;
                    case NeutralAbilityKind.AttackSpeedAura:
                        SyncAttackSpeedAura(a);
                        break;
                }
            }
        }

        private void SyncAttackSpeedAura(NeutralAbility a)
        {
            if (!auraSources.TryGetValue(a, out AttackSpeedSource source))
            {
                source = new AttackSpeedSource { Amount = a.amount };
                auraSources[a] = source;
                auraTargets[a] = new List<Unit>(4);
            }
            List<Unit> tracked = auraTargets[a];
            UnitRegistry.Query(unit.Position, a.radius, unit.Team, TeamFilter.Allies, buffer, includeStructures: false);
            if (!buffer.Contains(unit)) buffer.Add(unit);

            for (int i = tracked.Count - 1; i >= 0; i--)
            {
                Unit u = tracked[i];
                if (u != null && u.IsAlive && buffer.Contains(u))
                    continue;
                if (u != null) u.RemoveStatSource(source);
                tracked.RemoveAt(i);
            }
            foreach (Unit u in buffer)
            {
                if (u == null || !u.IsAlive || tracked.Contains(u))
                    continue;
                u.AddStatSource(source);
                tracked.Add(u);
            }
        }

        private void ReleaseAuras()
        {
            foreach (var pair in auraTargets)
            {
                AttackSpeedSource source = auraSources[pair.Key];
                foreach (Unit u in pair.Value)
                    if (u != null) u.RemoveStatSource(source);
                pair.Value.Clear();
            }
        }
    }
}
