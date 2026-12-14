using System.Collections.Generic;
using LastStand.Core;
using UnityEngine;

namespace LastStand.Abilities
{
    /// <summary>
    /// Усиление союзников вокруг героя (и его самого): броня, регенерация здоровья и скорость бега на время, по уровням.
    /// Повторное применение обновляет длительность (один id эффекта).
    /// </summary>
    [CreateAssetMenu(menuName = "Last Stand/Abilities/Area Buff", fileName = "Ability_AreaBuff")]
    public sealed class AreaBuffAbility : AbilityDefinition
    {
        [Header("Усиление (по уровням)")]
        public string buffId = "area_buff";
        public float[] duration = { 5f };
        public float[] armorBonus = { 4f };
        [Tooltip("Прибавка к регенерации здоровья, ед/с.")]
        public float[] healthRegenBonus = { 0f };
        [Tooltip("Процент скорости бега.")]
        public float[] moveSpeedPercent = { 0f };

        [Header("Визуал")]
        [Tooltip("Эффект на каждом союзнике на всё время действия.")]
        public GameObject auraVfx;
        [Tooltip("Вспышка вокруг героя при применении (масштаб 1 ≈ радиус 3 м).")]
        public GameObject castVfx;

        [System.NonSerialized] private StatusEffectData[] cache;
        private static readonly List<Unit> buffer = new List<Unit>(16);

        private void Reset()
        {
            targeting = AbilityTargeting.NoTarget;
            targetTeam = TeamFilter.Allies;
            castRange = new[] { 0f };
            areaRadius = new[] { 6f };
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
                armorBonus = CombatMath.ByLevel(armorBonus, level),
                healthRegenBonus = CombatMath.ByLevel(healthRegenBonus, level),
                moveSpeedPercent = CombatMath.ByLevel(moveSpeedPercent, level),
                attachedVfx = auraVfx,
                vfxHeight = 0f
            };
        }

        public override void Execute(in AbilityCastContext ctx)
        {
            Unit caster = ctx.Caster;
            float radius = AreaRadius(ctx.Level);
            if (castVfx != null)
                VfxPool.Spawn(castVfx, caster.Position + Vector3.up * 0.05f, Quaternion.identity, Mathf.Max(0.5f, radius / 3f));

            StatusEffectData buff = ForLevel(ctx.Level);
            UnitRegistry.Query(caster.Position, radius, caster.Team, TeamFilter.Allies, buffer);
            if (!buffer.Contains(caster))
                buffer.Add(caster);
            for (int i = 0; i < buffer.Count; i++)
                if (buffer[i] != null && buffer[i].IsAlive)
                    buffer[i].AddStatus(buff, caster);
            buffer.Clear();
        }

        public override string GetTooltip(int level)
        {
            string text = $"{description}\n\nArmor +{CombatMath.ByLevel(armorBonus, level):0}";
            float regen = CombatMath.ByLevel(healthRegenBonus, level);
            if (regen > 0f) text += $"  ·  Health regen +{regen:0}/s";
            float move = CombatMath.ByLevel(moveSpeedPercent, level);
            if (move != 0f) text += $"  ·  Move speed +{move:0}%";
            return text + $"  ·  {CombatMath.ByLevel(duration, level):0.#}s";
        }
    }
}
