using LastStand.Core;
using UnityEngine;

namespace LastStand.Abilities
{
    /// <summary>
    /// Усиление выбранного союзника (герой, крип или сам герой): регенерация здоровья на время, по уровням.
    /// </summary>
    [CreateAssetMenu(menuName = "Last Stand/Abilities/Target Buff", fileName = "Ability_TargetBuff")]
    public sealed class TargetBuffAbility : AbilityDefinition
    {
        [Header("Усиление (по уровням)")]
        public string buffId = "target_buff";
        public float[] duration = { 6f };
        [Tooltip("Прибавка к регенерации здоровья, ед/с.")]
        public float[] healthRegenBonus = { 6f };

        [Header("Визуал")]
        [Tooltip("Эффект на цели на всё время действия.")]
        public GameObject auraVfx;
        public GameObject castVfx;

        [System.NonSerialized] private StatusEffectData[] cache;

        private void Reset()
        {
            targeting = AbilityTargeting.UnitTarget;
            targetTeam = TeamFilter.Allies;
        }

        private void OnValidate() => cache = null;

        private StatusEffectData ForLevel(int level)
        {
            if (cache == null || cache.Length != maxLevel)
                cache = new StatusEffectData[maxLevel];
            int i = Mathf.Clamp(level - 1, 0, maxLevel - 1);
            return cache[i] ??= new StatusEffectData
            {
                id = buffId,
                isDebuff = false,
                duration = CombatMath.ByLevel(duration, level),
                healthRegenBonus = CombatMath.ByLevel(healthRegenBonus, level),
                attachedVfx = auraVfx,
                vfxHeight = 0f
            };
        }

        public override void Execute(in AbilityCastContext ctx)
        {
            Unit target = ctx.Target != null ? ctx.Target : ctx.Caster;
            if (target == null || !target.IsAlive)
                return;
            if (castVfx != null)
                VfxPool.Spawn(castVfx, target.Position + Vector3.up * 0.05f, Quaternion.identity);
            target.AddStatus(ForLevel(ctx.Level), ctx.Caster);
        }

        public override string GetTooltip(int level) =>
            $"{description}\n\nHealth regen +{CombatMath.ByLevel(healthRegenBonus, level):0}/s  ·  {CombatMath.ByLevel(duration, level):0.#}s";
    }
}
