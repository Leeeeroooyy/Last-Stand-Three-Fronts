using System.Collections;
using System.Collections.Generic;
using LastStand.Core;
using UnityEngine;

namespace LastStand.Abilities
{
    /// <summary>
    /// Удар-линия перед героем: мгновенный урон по врагам в полосе, а через echoDelay та же полоса
    /// бьёт ещё раз («эхо») — доля урона и замедление. Эхо срабатывает там, где был удар, даже если герой ушёл.
    /// </summary>
    [CreateAssetMenu(menuName = "Last Stand/Abilities/Echo Slash", fileName = "Ability_EchoSlash")]
    public sealed class EchoSlashAbility : AbilityDefinition
    {
        [Header("Удар")]
        public float[] damage = { 70f, 110f, 150f, 190f };
        public DamageType damageType = DamageType.Physical;

        [Header("Эхо")]
        public float echoDelay = 0.6f;
        [Tooltip("Урон эха в процентах от урона удара.")]
        public float[] echoPercent = { 60f };
        public float[] echoSlowDuration = { 1.2f };
        public StatusEffectData echoSlow = new StatusEffectData { id = "echo_slash_slow", duration = 1.2f, moveSpeedPercent = -35f };

        [Header("Визуал")]
        [Tooltip("Эффект, пролетающий вдоль полосы (повернут по +Z).")]
        public GameObject slashVfx;
        public float sweepTime = 0.12f;
        public float vfxHeight = 1f;
        public GameObject hitVfx;

        private void Reset()
        {
            targeting = AbilityTargeting.Direction;
            lineWidth = 2f;
            castRange = new[] { 6f };
        }

        public override void Execute(in AbilityCastContext ctx)
        {
            Unit caster = ctx.Caster;
            Vector3 dir = ctx.Direction;
            Vector3 start = caster.Position + dir * 0.3f;
            Vector3 end = caster.Position + dir * CastRange(ctx.Level);
            float dmg = CombatMath.ByLevel(damage, ctx.Level);

            Slash(caster, start, end, dmg, null, -1f);
            float echoDamage = dmg * CombatMath.ByLevel(echoPercent, ctx.Level) / 100f;
            AbilityEffects.Run(Echo(caster, start, end, echoDamage, CombatMath.ByLevel(echoSlowDuration, ctx.Level)));
        }

        private IEnumerator Echo(Unit caster, Vector3 start, Vector3 end, float dmg, float slowTime)
        {
            yield return new WaitForSeconds(echoDelay);
            if (caster != null)
                Slash(caster, start, end, dmg, slowTime > 0f ? echoSlow : null, slowTime);
        }

        private void Slash(Unit caster, Vector3 start, Vector3 end, float dmg, StatusEffectData status, float statusTime)
        {
            if (slashVfx != null)
                AbilityEffects.Run(Sweep(start, end));
            var buffer = new List<Unit>(12);
            UnitRegistry.QueryCapsule(start, end, lineWidth * 0.5f, caster.Team, targetTeam, buffer);
            for (int i = 0; i < buffer.Count; i++)
                AbilityEffects.HitUnit(caster, buffer[i], dmg, damageType, element, status, statusTime, hitVfx);
        }

        private IEnumerator Sweep(Vector3 start, Vector3 end)
        {
            Vector3 dir = end - start;
            dir.y = 0f;
            Quaternion rot = dir.sqrMagnitude > 0.001f ? Quaternion.LookRotation(dir) : Quaternion.identity;
            GameObject vfx = VfxPool.Spawn(slashVfx, AbilityEffects.OnGround(start) + Vector3.up * vfxHeight, rot);
            float t = 0f;
            while (t < 1f && vfx != null)
            {
                t = Mathf.Min(1f, t + Time.deltaTime / Mathf.Max(0.02f, sweepTime));
                Vector3 p = Vector3.Lerp(start, end, t);
                vfx.transform.position = AbilityEffects.OnGround(p) + Vector3.up * vfxHeight;
                yield return null;
            }
            yield return new WaitForSeconds(0.1f);
            if (vfx != null)
                VfxPool.Release(vfx);
        }

        public override string GetTooltip(int level)
        {
            float dmg = CombatMath.ByLevel(damage, level);
            return $"{description}\n\nDamage: {dmg:0}  ·  Echo: {dmg * CombatMath.ByLevel(echoPercent, level) / 100f:0} after {echoDelay:0.#}s";
        }
    }
}
