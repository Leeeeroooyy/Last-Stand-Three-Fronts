using System.Collections;
using LastStand.Core;
using UnityEngine;

namespace LastStand.Abilities
{
    /// <summary>
    /// Удар по области «хором»: несколько снарядов-лягушек по дуге летят от героя в случайные точки круга;
    /// после приземления вся область получает урон и оглушение (каждый враг — один раз).
    /// </summary>
    [CreateAssetMenu(menuName = "Last Stand/Abilities/Frog Chorus", fileName = "Ability_FrogChorus")]
    public sealed class FrogChorusAbility : AbilityDefinition
    {
        [Header("Лягушки")]
        [Min(1)] public int frogCount = 5;
        [Tooltip("Время полёта лягушки, с (урон — когда приземлилась последняя).")]
        public float flightTime = 0.5f;
        [Tooltip("Разброс времени полёта: доля от flightTime (лягушки приземляются не одновременно).")]
        [Range(0f, 0.5f)] public float flightTimeSpread = 0.25f;
        public float arcHeight = 2.2f;

        [Header("Приземление")]
        public float[] damage = { 70f };
        public DamageType damageType = DamageType.Magical;
        [Tooltip("Оглушение по уровням, с (0 — без оглушения).")]
        public float[] stunDuration = { 0.6f };
        public StatusEffectData stun = new StatusEffectData { id = "stun", duration = 0.6f, states = UnitStates.Stunned, vfxHeight = 1.05f };

        [Header("Визуал")]
        [Tooltip("Снаряд-лягушка (возвращается в пул кодом).")]
        public GameObject frogVfx;
        [Tooltip("Эффект в точке приземления каждой лягушки.")]
        public GameObject landVfx;
        public float landVfxScale = 0.4f;
        public GameObject hitVfx;

        private void Reset()
        {
            targeting = AbilityTargeting.Point;
            areaRadius = new[] { 3.5f };
        }

        public override void Execute(in AbilityCastContext ctx)
        {
            Vector3 center = AbilityEffects.OnGround(ctx.Point);
            AbilityEffects.Run(Chorus(ctx.Caster, ctx.Level, ctx.Caster.HitPosition, center));
        }

        private IEnumerator Chorus(Unit caster, int level, Vector3 start, Vector3 center)
        {
            float radius = AreaRadius(level);
            int count = Mathf.Max(1, frogCount);
            float total = Mathf.Max(0.05f, flightTime);

            // Один раз на применение: точки приземления, время полёта и снаряды.
            var targets = new Vector3[count];
            var times = new float[count];
            var frogs = new GameObject[count];
            for (int i = 0; i < count; i++)
            {
                Vector2 r = MatchRandom.InsideUnitCircle() * (radius * 0.85f);
                targets[i] = AbilityEffects.OnGround(center + new Vector3(r.x, 0f, r.y));
                times[i] = total * (1f - flightTimeSpread * MatchRandom.Value);
                Vector3 dir = CombatMath.Flat(targets[i] - start);
                Quaternion rot = dir.sqrMagnitude > 0.0001f ? Quaternion.LookRotation(dir) : Quaternion.identity;
                frogs[i] = frogVfx != null ? VfxPool.Spawn(frogVfx, start, rot) : null;
            }

            float t = 0f;
            int landed = 0;
            while (landed < count)
            {
                t += Time.deltaTime;
                for (int i = 0; i < count; i++)
                {
                    if (times[i] < 0f)
                        continue;
                    float k = Mathf.Clamp01(t / times[i]);
                    if (frogs[i] != null)
                    {
                        Vector3 p = Vector3.Lerp(start, targets[i], k);
                        p.y += arcHeight * 4f * k * (1f - k);
                        frogs[i].transform.position = p;
                    }
                    if (k < 1f)
                        continue;

                    if (frogs[i] != null)
                        VfxPool.Release(frogs[i]);
                    frogs[i] = null;
                    if (landVfx != null)
                        VfxPool.Spawn(landVfx, targets[i] + Vector3.up * 0.05f, Quaternion.identity, landVfxScale);
                    times[i] = -1f;
                    landed++;
                }
                if (landed < count)
                    yield return null;
            }

            if (caster == null)
                yield break;
            float stunTime = CombatMath.ByLevel(stunDuration, level);
            AbilityEffects.DamageArea(caster, center, radius, CombatMath.ByLevel(damage, level), damageType, element,
                targetTeam, stunTime > 0f ? stun : null, stunTime, hitVfx);
        }

        public override string GetTooltip(int level) =>
            $"{description}\n\nDamage: {CombatMath.ByLevel(damage, level):0}  ·  Stun: {CombatMath.ByLevel(stunDuration, level):0.##}s  ·  Radius: {AreaRadius(level):0.#} m";
    }
}
