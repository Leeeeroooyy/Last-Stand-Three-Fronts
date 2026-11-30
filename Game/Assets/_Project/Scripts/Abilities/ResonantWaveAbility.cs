using System.Collections;
using System.Collections.Generic;
using LastStand.Core;
using UnityEngine;

namespace LastStand.Abilities
{
    /// <summary>
    /// Волна-линия вперёд от героя: союзникам на пути — ускорение бега и атаки, врагам — такое же замедление.
    /// Сам заклинатель волной не задевается.
    /// </summary>
    [CreateAssetMenu(menuName = "Last Stand/Abilities/Resonant Wave", fileName = "Ability_ResonantWave")]
    public sealed class ResonantWaveAbility : AbilityDefinition
    {
        [Header("Волна")]
        [Tooltip("Время, за которое волна проходит всю длину (дальность каста), с.")]
        public float travelTime = 0.4f;
        [Tooltip("Высота эффекта волны над землёй, м.")]
        public float vfxHeight = 0.15f;

        [Header("Эффект (по уровням)")]
        public float[] duration = { 2f };
        [Tooltip("Скорость бега, %: союзникам +, врагам −.")]
        public float[] moveSpeedPercent = { 20f };
        [Tooltip("Скорость атаки: союзникам +, врагам −.")]
        public float[] attackSpeed = { 25f };
        public string allyBuffId = "resonant_wave_haste";
        public string enemyDebuffId = "resonant_wave_slow";

        [Header("Визуал")]
        public GameObject waveVfx;
        public GameObject allyHitVfx;
        public GameObject enemyHitVfx;

        [System.NonSerialized] private StatusEffectData[] allyCache;
        [System.NonSerialized] private StatusEffectData[] enemyCache;

        private void Reset()
        {
            targeting = AbilityTargeting.Direction;
            targetTeam = TeamFilter.All;
            lineWidth = 3f;
            castRange = new[] { 10f };
        }

        private void OnValidate()
        {
            allyCache = null;
            enemyCache = null;
        }

        private StatusEffectData ForLevel(int level, bool ally)
        {
            if (allyCache == null || allyCache.Length != maxLevel)
                allyCache = new StatusEffectData[maxLevel];
            if (enemyCache == null || enemyCache.Length != maxLevel)
                enemyCache = new StatusEffectData[maxLevel];
            int i = Mathf.Clamp(level - 1, 0, maxLevel - 1);
            float sign = ally ? 1f : -1f;
            StatusEffectData[] cache = ally ? allyCache : enemyCache;
            return cache[i] ??= new StatusEffectData
            {
                id = ally ? allyBuffId : enemyDebuffId,
                isDebuff = !ally,
                duration = CombatMath.ByLevel(duration, level),
                moveSpeedPercent = sign * CombatMath.ByLevel(moveSpeedPercent, level),
                attackSpeedBonus = sign * CombatMath.ByLevel(attackSpeed, level),
                vfxHeight = 0f
            };
        }

        public override void Execute(in AbilityCastContext ctx)
        {
            Vector3 dir = ctx.Direction;
            Vector3 start = ctx.Caster.Position + dir * (ctx.Caster.Radius + 0.3f);
            AbilityEffects.Run(Travel(ctx.Caster, ctx.Level, start, dir, CastRange(ctx.Level)));
        }

        private IEnumerator Travel(Unit caster, int level, Vector3 start, Vector3 dir, float length)
        {
            Quaternion rot = Quaternion.LookRotation(dir);
            GameObject vfx = waveVfx != null ? VfxPool.Spawn(waveVfx, start + Vector3.up * vfxHeight, rot) : null;
            var hits = new HashSet<Unit>();
            var buffer = new List<Unit>(16);
            float speed = length / Mathf.Max(0.05f, travelTime);
            StatusEffectData allyData = ForLevel(level, true);
            StatusEffectData enemyData = ForLevel(level, false);
            float travelled = 0f;
            Vector3 prev = start;

            while (travelled < length && caster != null)
            {
                travelled = Mathf.Min(length, travelled + speed * Time.deltaTime);
                Vector3 cur = start + dir * travelled;

                UnitRegistry.QueryCapsule(prev, cur, lineWidth * 0.5f, caster.Team, targetTeam, buffer);
                for (int i = 0; i < buffer.Count; i++)
                {
                    Unit u = buffer[i];
                    if (u == caster || !hits.Add(u))
                        continue;
                    bool ally = !CombatMath.IsEnemy(caster.Team, u.Team);
                    if (!ally && u.IsInvulnerable)
                        continue;
                    u.AddStatus(ally ? allyData : enemyData, caster);
                    GameObject hit = ally ? allyHitVfx : enemyHitVfx;
                    if (hit != null)
                        VfxPool.Spawn(hit, u.HitPosition, Quaternion.identity);
                }

                if (vfx != null)
                {
                    Vector3 ground = AbilityEffects.OnGround(cur);
                    vfx.transform.position = new Vector3(cur.x, ground.y + vfxHeight, cur.z);
                }
                prev = cur;
                yield return null;
            }

            if (vfx != null)
                VfxPool.Release(vfx);
        }

        public override string GetTooltip(int level) =>
            $"{description}\n\nAllies: +{CombatMath.ByLevel(moveSpeedPercent, level):0}% move speed, +{CombatMath.ByLevel(attackSpeed, level):0} attack speed  ·  " +
            $"Enemies: −{CombatMath.ByLevel(moveSpeedPercent, level):0}% / −{CombatMath.ByLevel(attackSpeed, level):0}  ·  {CombatMath.ByLevel(duration, level):0.#}s";
    }
}
