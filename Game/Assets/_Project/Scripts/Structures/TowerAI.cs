using LastStand.Core;
using LastStand.Map;
using LastStand.Units;
using UnityEngine;

namespace LastStand.Structures
{
    /// <summary>
    /// Башня: держит цель, пока та в радиусе; ищет ближайшего врага;
    /// переключается на вражеского героя, атакующего союзного героя в зоне башни.
    /// Нейтральных крипов башня не атакует никогда.
    /// </summary>
    [RequireComponent(typeof(Unit), typeof(UnitAttack))]
    [DisallowMultipleComponent]
    public sealed class TowerAI : MonoBehaviour
    {
        private Unit unit;
        private UnitAttack attack;
        private Unit target;
        private float nextThink;

        /// <summary>Текущая цель башни (null — нет цели).</summary>
        public Unit Target => target;

        private void Awake()
        {
            unit = GetComponent<Unit>();
            attack = GetComponent<UnitAttack>();
        }

        private void OnEnable()
        {
            Unit.AnyDamaged += OnAnyDamaged;
            HeroAggro.Triggered += OnHeroAggression;
        }

        private void OnDisable()
        {
            Unit.AnyDamaged -= OnAnyDamaged;
            HeroAggro.Triggered -= OnHeroAggression;
        }

        private void Update()
        {
            if (!unit.IsAlive)
                return;

            if (Time.time >= nextThink)
            {
                nextThink = Time.time + 0.2f;
                if (target != null && (!IsValidTarget(target) || !attack.InRange(target)))
                    target = null;
                if (target == null)
                    target = UnitRegistry.FindClosest(unit.Position, unit.Team, TeamFilter.Enemies,
                        unit.AttackRange + unit.Radius, unit, includeStructures: false, includeNeutrals: false, includeSouls: false);
            }

            if (target != null && attack.Tick(target) == AttackStatus.NoTarget)
                target = null;
        }

        /// <summary>Башня бьёт только живых уязвимых врагов, но не нейтралов.</summary>
        private static bool IsValidTarget(Unit candidate) =>
            candidate.IsAlive && !candidate.IsInvulnerable && candidate.Team != TeamSide.Neutral && !candidate.IsSoul;

        private void OnAnyDamaged(Unit victim, DamageInfo info, float amount)
        {
            if (!info.IsAttack || info.Source == null)
                return;
            OnHeroAggression(info.Source, victim);
        }

        /// <summary>Вражеский герой напал (приказ или удар) на союзного героя в зоне башни — башня бьёт агрессора.</summary>
        private void OnHeroAggression(Unit aggressor, Unit victim)
        {
            if (!unit.IsAlive || aggressor == null || victim == null || !victim.IsHero || victim.Team != unit.Team)
                return;
            if (!aggressor.IsHero || aggressor.Team == TeamSide.Neutral || !CombatMath.IsEnemy(unit.Team, aggressor.Team) ||
                aggressor == target)
                return;
            if (attack.InRange(aggressor) && attack.InRange(victim, 2f))
                target = aggressor;
        }
    }
}
