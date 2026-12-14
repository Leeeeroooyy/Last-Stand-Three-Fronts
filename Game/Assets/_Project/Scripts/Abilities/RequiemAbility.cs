using LastStand.Core;
using UnityEngine;

namespace LastStand.Abilities
{
    /// <summary>
    /// Выброс собранных душ вокруг героя: урон врагам в радиусе растёт от душ пассива <see cref="SoulHarvestPassive"/>,
    /// враги в ужасе — замедлены и не могут атаковать. Души не расходуются.
    /// </summary>
    [CreateAssetMenu(menuName = "Last Stand/Abilities/Requiem", fileName = "Ability_Requiem")]
    public sealed class RequiemAbility : AbilityDefinition
    {
        [Header("Удар (по уровням)")]
        public float[] damage = { 100f, 150f, 200f };
        [Tooltip("Дополнительный урон за каждую душу.")]
        public float[] damagePerSoul = { 4f, 5f, 6f };
        public DamageType damageType = DamageType.Magical;
        public float[] dreadDuration = { 1.5f, 2f, 2.5f };
        public StatusEffectData dread = new StatusEffectData
        {
            id = "requiem_dread", duration = 1.5f, moveSpeedPercent = -40f, states = UnitStates.Disarmed
        };

        [Header("Визуал")]
        [Tooltip("Взрыв вокруг героя (масштаб 1 ≈ радиус 3 м).")]
        public GameObject castVfx;
        public GameObject hitVfx;

        private void Reset()
        {
            targeting = AbilityTargeting.NoTarget;
            isUltimate = true;
            maxLevel = 3;
            areaRadius = new[] { 6f };
            castRange = new[] { 0f };
        }

        public override void Execute(in AbilityCastContext ctx)
        {
            Unit caster = ctx.Caster;
            int level = ctx.Level;
            float radius = AreaRadius(level);
            Vector3 center = AbilityEffects.OnGround(caster.Position);
            if (castVfx != null)
                VfxPool.Spawn(castVfx, center + Vector3.up * 0.05f, Quaternion.identity, Mathf.Max(0.5f, radius / 3f));

            var souls = caster.GetComponent<SoulHarvestRunner>();
            float dmg = CombatMath.ByLevel(damage, level) +
                        (souls != null ? souls.Souls : 0) * CombatMath.ByLevel(damagePerSoul, level);
            AbilityEffects.DamageArea(caster, center, radius, dmg, damageType, element, targetTeam, dread,
                CombatMath.ByLevel(dreadDuration, level), hitVfx);
        }

        public override string GetTooltip(int level) =>
            $"{description}\n\nDamage: {CombatMath.ByLevel(damage, level):0} + {CombatMath.ByLevel(damagePerSoul, level):0.#} per soul  ·  " +
            $"dread {CombatMath.ByLevel(dreadDuration, level):0.#}s (slow {-dread.moveSpeedPercent:0}%, disarm)";
    }
}
