using System.Collections;
using System.Collections.Generic;
using LastStand.Core;
using UnityEngine;

namespace LastStand.Abilities
{
    /// <summary>
    /// Дымовая завеса вокруг героя: удар по врагам в радиусе (метки пассива <see cref="RavenMarkRunner"/>
    /// на них сразу взрываются), облако держится duration секунд и замедляет и обезмолвливает врагов внутри.
    /// Сам герой получает ускорение.
    /// </summary>
    [CreateAssetMenu(menuName = "Last Stand/Abilities/Veil", fileName = "Ability_Veil")]
    public sealed class VeilAbility : AbilityDefinition
    {
        [Header("Облако")]
        public float[] duration = { 4f, 5f, 6f };
        public float tickInterval = 0.25f;
        public float[] damage = { 100f, 175f, 250f };
        public DamageType damageType = DamageType.Magical;
        [Tooltip("Эффект на врагах в облаке (обновляется каждый тик, держится ещё немного после выхода).")]
        public StatusEffectData inside = new StatusEffectData
        {
            id = "veil_smoke", duration = 0.6f, moveSpeedPercent = -30f, states = UnitStates.Silenced
        };

        [Header("Герой")]
        public float[] hasteDuration = { 4f, 5f, 6f };
        public float[] hasteMovePercent = { 20f, 25f, 30f };
        public float[] hasteAttackSpeed = { 40f, 60f, 80f };
        public string hasteId = "veil_haste";

        [Header("Визуал")]
        [Tooltip("Облако (масштаб 1 ≈ радиус 2,5 м), повторяется, пока облако держится.")]
        public GameObject cloudVfx;
        public float cloudRepeat = 1.2f;
        public GameObject castVfx;
        public GameObject hitVfx;
        public GameObject hasteVfx;

        [System.NonSerialized] private StatusEffectData[] hasteCache;

        private void Reset()
        {
            targeting = AbilityTargeting.NoTarget;
            isUltimate = true;
            maxLevel = 3;
            areaRadius = new[] { 5f };
            castRange = new[] { 0f };
        }

        private void OnValidate() => hasteCache = null;

        private StatusEffectData Haste(int level)
        {
            if (hasteCache == null || hasteCache.Length != maxLevel)
                hasteCache = new StatusEffectData[maxLevel];
            int i = Mathf.Clamp(level - 1, 0, maxLevel - 1);
            return hasteCache[i] ??= new StatusEffectData
            {
                id = hasteId,
                isDebuff = false,
                duration = CombatMath.ByLevel(hasteDuration, level),
                moveSpeedPercent = CombatMath.ByLevel(hasteMovePercent, level),
                attackSpeedBonus = CombatMath.ByLevel(hasteAttackSpeed, level),
                attachedVfx = hasteVfx,
                vfxHeight = 0f
            };
        }

        public override void Execute(in AbilityCastContext ctx)
        {
            Unit caster = ctx.Caster;
            int level = ctx.Level;
            Vector3 center = AbilityEffects.OnGround(caster.Position);
            float radius = AreaRadius(level);

            if (castVfx != null)
                VfxPool.Spawn(castVfx, center + Vector3.up * 0.05f, Quaternion.identity, Mathf.Max(0.5f, radius / 3f));
            caster.AddStatus(Haste(level), caster);

            var marks = caster.GetComponent<RavenMarkRunner>();
            var buffer = new List<Unit>(16);
            UnitRegistry.Query(center, radius, caster.Team, targetTeam, buffer);
            float dmg = CombatMath.ByLevel(damage, level);
            for (int i = 0; i < buffer.Count; i++)
            {
                Unit u = buffer[i];
                AbilityEffects.HitUnit(caster, u, dmg, damageType, element, inside, -1f, hitVfx);
                if (marks != null)
                    marks.DetonateIfMarked(u);
            }

            AbilityEffects.Run(Cloud(caster, center, radius, CombatMath.ByLevel(duration, level)));
        }

        private IEnumerator Cloud(Unit caster, Vector3 center, float radius, float time)
        {
            var buffer = new List<Unit>(16);
            float end = Time.time + time;
            float nextCloud = 0f;
            float scale = Mathf.Max(0.5f, radius / 2.5f);
            while (Time.time < end)
            {
                if (cloudVfx != null && Time.time >= nextCloud)
                {
                    VfxPool.Spawn(cloudVfx, center + Vector3.up * 0.2f, Quaternion.identity, scale);
                    nextCloud = Time.time + cloudRepeat;
                }
                if (caster != null)
                {
                    UnitRegistry.Query(center, radius, caster.Team, targetTeam, buffer);
                    for (int i = 0; i < buffer.Count; i++)
                        buffer[i].AddStatus(inside, caster);
                }
                yield return new WaitForSeconds(tickInterval);
            }
        }

        public override string GetTooltip(int level) =>
            $"{description}\n\nDamage: {CombatMath.ByLevel(damage, level):0}  ·  Cloud {CombatMath.ByLevel(duration, level):0.#}s  ·  " +
            $"Haste +{CombatMath.ByLevel(hasteMovePercent, level):0}% move, +{CombatMath.ByLevel(hasteAttackSpeed, level):0} attack speed";
    }
}
