using LastStand.Core;
using UnityEngine;

namespace LastStand.Abilities
{
    /// <summary>
    /// Ультимейт-аура вокруг героя на время. Эффект зависит от ТЕКУЩЕЙ стойки героя (HeroStance)
    /// и меняется на лету, если стойка сменилась: A — урон атаки союзникам +%, врагам −%;
    /// B — лечение союзников и магический урон врагам в секунду; C — скорость бега союзникам +%, врагам −%.
    /// Работу ауры выполняет компонент <see cref="AnthemAura"/> на герое.
    /// </summary>
    [CreateAssetMenu(menuName = "Last Stand/Abilities/Anthem", fileName = "Ability_Anthem")]
    public sealed class AnthemAbility : AbilityDefinition
    {
        [Header("Аура")]
        public float[] duration = { 10f };
        [Tooltip("Интервал тика ауры, с.")]
        [Min(0.05f)] public float tickInterval = 0.25f;

        [Header("Стойка A — Атака (по уровням)")]
        [Tooltip("Урон атаки, %: союзникам +, врагам −.")]
        public float[] damagePercent = { 15f };

        [Header("Стойка B — Защита (по уровням)")]
        [Tooltip("Лечение союзников, ед/с.")]
        public float[] healPerSecond = { 20f };
        [Tooltip("Урон врагам, ед/с.")]
        public float[] damagePerSecond = { 20f };
        public DamageType damageType = DamageType.Magical;

        [Header("Стойка C — Темп (по уровням)")]
        [Tooltip("Скорость бега, %: союзникам +, врагам −.")]
        public float[] moveSpeedPercent = { 15f };
        public string hasteId = "anthem_haste";
        public string slowId = "anthem_slow";

        [Header("Визуал")]
        [Tooltip("Кольцо ауры на земле (квад 1×1, масштабируется под радиус; цвет — цвет стойки).")]
        public GameObject ringVfx;
        public GameObject castVfx;

        [System.NonSerialized] private StatusEffectData[] hasteCache;
        [System.NonSerialized] private StatusEffectData[] slowCache;

        private void Reset()
        {
            targeting = AbilityTargeting.NoTarget;
            targetTeam = TeamFilter.All;
            isUltimate = true;
            maxLevel = 3;
            areaRadius = new[] { 9f };
        }

        private void OnValidate()
        {
            hasteCache = null;
            slowCache = null;
        }

        public float Duration(int level) => CombatMath.ByLevel(duration, level);
        public float DamagePercent(int level) => CombatMath.ByLevel(damagePercent, level);
        public float HealPerSecond(int level) => CombatMath.ByLevel(healPerSecond, level);
        public float DamagePerSecond(int level) => CombatMath.ByLevel(damagePerSecond, level);

        /// <summary>Ускорение союзников в стойке C (длительность чуть больше тика — эффект обновляется каждый тик).</summary>
        public StatusEffectData HasteFor(int level) => SpeedFor(level, true);

        /// <summary>Замедление врагов в стойке C.</summary>
        public StatusEffectData SlowFor(int level) => SpeedFor(level, false);

        private StatusEffectData SpeedFor(int level, bool ally)
        {
            if (hasteCache == null || hasteCache.Length != maxLevel)
                hasteCache = new StatusEffectData[maxLevel];
            if (slowCache == null || slowCache.Length != maxLevel)
                slowCache = new StatusEffectData[maxLevel];
            int i = Mathf.Clamp(level - 1, 0, maxLevel - 1);
            StatusEffectData[] cache = ally ? hasteCache : slowCache;
            return cache[i] ??= new StatusEffectData
            {
                id = ally ? hasteId : slowId,
                isDebuff = !ally,
                duration = tickInterval + 0.15f,
                moveSpeedPercent = (ally ? 1f : -1f) * CombatMath.ByLevel(moveSpeedPercent, level),
                vfxHeight = 0f
            };
        }

        public override void Execute(in AbilityCastContext ctx)
        {
            Unit caster = ctx.Caster;
            if (caster == null)
                return;
            if (castVfx != null)
                VfxPool.Spawn(castVfx, caster.Position + Vector3.up * 0.05f, Quaternion.identity);
            var aura = caster.GetComponent<AnthemAura>();
            if (aura == null)
                aura = caster.gameObject.AddComponent<AnthemAura>();
            aura.Begin(this, ctx.Level);
        }

        public override string GetTooltip(int level) =>
            $"{description}\n\nRadius {AreaRadius(level):0} m  ·  {Duration(level):0}s\n" +
            $"A: allies +{DamagePercent(level):0}% damage, enemies −{DamagePercent(level):0}%\n" +
            $"B: allies heal {HealPerSecond(level):0}/s, enemies take {DamagePerSecond(level):0}/s\n" +
            $"C: allies +{CombatMath.ByLevel(moveSpeedPercent, level):0}% move speed, enemies −{CombatMath.ByLevel(moveSpeedPercent, level):0}%";
    }
}
