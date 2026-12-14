using LastStand.Core;
using LastStand.Units;
using UnityEngine;

namespace LastStand.Abilities
{
    /// <summary>
    /// Рывок к выбранному врагу и удар: урон растёт от душ пассива <see cref="SoulHarvestPassive"/>, цель замедляется.
    /// Если цель за время рывка ушла дальше strikeReach, удар не проходит.
    /// </summary>
    [CreateAssetMenu(menuName = "Last Stand/Abilities/Soul Rend", fileName = "Ability_SoulRend")]
    public sealed class SoulRendAbility : AbilityDefinition
    {
        [Header("Рывок")]
        public float dashSpeed = 40f;
        public float arcHeight = 0.4f;
        [Tooltip("Дальность удара после рывка (от края до края), м.")]
        public float strikeReach = 2.5f;

        [Header("Удар (по уровням)")]
        public float[] damage = { 60f, 100f, 140f, 180f };
        [Tooltip("Дополнительный урон за каждую душу.")]
        public float[] damagePerSoul = { 2f, 3f, 4f, 5f };
        public DamageType damageType = DamageType.Physical;
        public float[] slowDuration = { 1.5f };
        public StatusEffectData onHit = new StatusEffectData { id = "soul_rend_slow", duration = 1.5f, moveSpeedPercent = -30f };

        [Header("Визуал")]
        public GameObject takeoffVfx;
        public GameObject hitVfx;

        private void Reset()
        {
            targeting = AbilityTargeting.UnitTarget;
            targetTeam = TeamFilter.Enemies;
        }

        public override void Execute(in AbilityCastContext ctx)
        {
            Unit caster = ctx.Caster;
            Unit target = ctx.Target;
            if (caster == null || target == null)
                return;
            int level = ctx.Level;
            var souls = caster.GetComponent<SoulHarvestRunner>();
            float dmg = CombatMath.ByLevel(damage, level) +
                        (souls != null ? souls.Souls : 0) * CombatMath.ByLevel(damagePerSoul, level);

            var motor = caster.GetComponent<UnitMotor>();
            Vector3 to = CombatMath.Flat(target.Position - caster.Position);
            float stop = caster.Radius + target.Radius + 0.3f;
            if (motor == null || to.magnitude <= stop + 0.5f)
            {
                Strike(caster, target, dmg, level);
                return;
            }

            if (takeoffVfx != null)
                VfxPool.Spawn(takeoffVfx, caster.Position, Quaternion.identity);
            Vector3 destination = target.Position - to.normalized * stop;
            motor.Dash(destination, dashSpeed, arcHeight, () => Strike(caster, target, dmg, level));
        }

        private void Strike(Unit caster, Unit target, float dmg, int level)
        {
            if (caster == null || !caster.IsAlive || target == null || !target.IsAlive)
                return;
            if (CombatMath.EdgeDistance(caster, target) > strikeReach)
                return;
            AbilityEffects.HitUnit(caster, target, dmg, damageType, element, onHit, CombatMath.ByLevel(slowDuration, level), hitVfx);
        }

        public override string GetTooltip(int level) =>
            $"{description}\n\nDamage: {CombatMath.ByLevel(damage, level):0} + {CombatMath.ByLevel(damagePerSoul, level):0.#} per soul  ·  " +
            $"slow {-onHit.moveSpeedPercent:0}% for {CombatMath.ByLevel(slowDuration, level):0.#}s";
    }
}
