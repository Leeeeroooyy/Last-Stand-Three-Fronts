using System.Collections;
using System.Collections.Generic;
using LastStand.Core;
using UnityEngine;

namespace LastStand.Abilities
{
    /// <summary>
    /// «Крепость» вокруг героя на время: удар щитом о землю при применении (урон и оглушение врагов в радиусе),
    /// затем область следует за героем — враги в ней получают периодический урон и замедление, союзники — броню.
    /// Сам герой получает большую прибавку к броне и регенерации.
    /// </summary>
    [CreateAssetMenu(menuName = "Last Stand/Abilities/Fortress", fileName = "Ability_Fortress")]
    public sealed class FortressAbility : AbilityDefinition
    {
        [Header("Удар при применении")]
        public float[] damage = { 100f, 150f, 200f };
        public DamageType damageType = DamageType.Magical;
        public float[] stunDuration = { 1f, 1.25f, 1.5f };
        public StatusEffectData stun = new StatusEffectData { id = "stun", duration = 1f, states = UnitStates.Stunned };

        [Header("Область (следует за героем)")]
        public float[] duration = { 6f, 7f, 8f };
        public float tickInterval = 0.5f;
        [Tooltip("Урон в секунду врагам внутри.")]
        public float[] damagePerSecond = { 30f, 45f, 60f };
        [Tooltip("Эффект на врагах внутри (обновляется каждый тик, держится ещё немного после выхода).")]
        public StatusEffectData inside = new StatusEffectData { id = "fortress_ground", duration = 0.75f, moveSpeedPercent = -25f };

        [Header("Герой и союзники (по уровням)")]
        public string selfId = "fortress_self";
        public float[] selfArmor = { 12f, 16f, 20f };
        public float[] selfHealthRegen = { 10f, 15f, 20f };
        public string allyId = "fortress_ally";
        public float[] allyArmor = { 5f, 7f, 9f };

        [Header("Визуал")]
        [Tooltip("Удар о землю при применении (масштаб 1 ≈ радиус 3 м).")]
        public GameObject castVfx;
        [Tooltip("Волна по краю области, повторяется, пока область держится.")]
        public GameObject pulseVfx;
        public float pulseRepeat = 1f;
        public GameObject selfVfx;
        public GameObject allyVfx;
        public GameObject hitVfx;

        [System.NonSerialized] private StatusEffectData[] selfCache;
        [System.NonSerialized] private StatusEffectData[] allyCache;

        private void Reset()
        {
            targeting = AbilityTargeting.NoTarget;
            isUltimate = true;
            maxLevel = 3;
            areaRadius = new[] { 5f };
            castRange = new[] { 0f };
        }

        private void OnValidate()
        {
            selfCache = null;
            allyCache = null;
        }

        private StatusEffectData Self(int level)
        {
            if (selfCache == null || selfCache.Length != maxLevel)
                selfCache = new StatusEffectData[maxLevel];
            int i = Mathf.Clamp(level - 1, 0, maxLevel - 1);
            return selfCache[i] ??= new StatusEffectData
            {
                id = selfId,
                isDebuff = false,
                duration = CombatMath.ByLevel(duration, level),
                armorBonus = CombatMath.ByLevel(selfArmor, level),
                healthRegenBonus = CombatMath.ByLevel(selfHealthRegen, level),
                attachedVfx = selfVfx,
                vfxHeight = 0f
            };
        }

        private StatusEffectData Ally(int level)
        {
            if (allyCache == null || allyCache.Length != maxLevel)
                allyCache = new StatusEffectData[maxLevel];
            int i = Mathf.Clamp(level - 1, 0, maxLevel - 1);
            return allyCache[i] ??= new StatusEffectData
            {
                id = allyId,
                isDebuff = false,
                duration = Mathf.Max(0.6f, tickInterval * 2f),
                armorBonus = CombatMath.ByLevel(allyArmor, level),
                attachedVfx = allyVfx,
                vfxHeight = 0f
            };
        }

        public override void Execute(in AbilityCastContext ctx)
        {
            Unit caster = ctx.Caster;
            int level = ctx.Level;
            float radius = AreaRadius(level);
            Vector3 center = AbilityEffects.OnGround(caster.Position);

            if (castVfx != null)
                VfxPool.Spawn(castVfx, center + Vector3.up * 0.05f, Quaternion.identity, Mathf.Max(0.5f, radius / 3f));
            caster.AddStatus(Self(level), caster);
            AbilityEffects.DamageArea(caster, center, radius, CombatMath.ByLevel(damage, level), damageType, element,
                TeamFilter.Enemies, stun, CombatMath.ByLevel(stunDuration, level), hitVfx);

            AbilityEffects.Run(Hold(caster, level, radius, CombatMath.ByLevel(duration, level)));
        }

        private IEnumerator Hold(Unit caster, int level, float radius, float time)
        {
            var buffer = new List<Unit>(16);
            float end = Time.time + time;
            float nextPulse = Time.time + pulseRepeat;
            float tickDamage = CombatMath.ByLevel(damagePerSecond, level) * tickInterval;
            StatusEffectData ally = Ally(level);
            float scale = Mathf.Max(0.5f, radius / 3f);
            while (Time.time < end && caster != null && caster.IsAlive)
            {
                Vector3 center = caster.Position;
                if (pulseVfx != null && Time.time >= nextPulse)
                {
                    VfxPool.Spawn(pulseVfx, AbilityEffects.OnGround(center) + Vector3.up * 0.05f, Quaternion.identity, scale);
                    nextPulse = Time.time + pulseRepeat;
                }

                UnitRegistry.Query(center, radius, caster.Team, TeamFilter.Enemies, buffer);
                for (int i = 0; i < buffer.Count; i++)
                    AbilityEffects.HitUnit(caster, buffer[i], tickDamage, damageType, element, inside);

                UnitRegistry.Query(center, radius, caster.Team, TeamFilter.Allies, buffer);
                for (int i = 0; i < buffer.Count; i++)
                    if (buffer[i] != caster && buffer[i].IsAlive)
                        buffer[i].AddStatus(ally, caster);

                yield return new WaitForSeconds(tickInterval);
            }
        }

        public override string GetTooltip(int level) =>
            $"{description}\n\nImpact: {CombatMath.ByLevel(damage, level):0} damage, stun {CombatMath.ByLevel(stunDuration, level):0.##}s  ·  " +
            $"{CombatMath.ByLevel(damagePerSecond, level):0} damage/s inside  ·  {CombatMath.ByLevel(duration, level):0.#}s\n" +
            $"Self: armor +{CombatMath.ByLevel(selfArmor, level):0}, health regen +{CombatMath.ByLevel(selfHealthRegen, level):0}/s  ·  " +
            $"Allies inside: armor +{CombatMath.ByLevel(allyArmor, level):0}";
    }
}
