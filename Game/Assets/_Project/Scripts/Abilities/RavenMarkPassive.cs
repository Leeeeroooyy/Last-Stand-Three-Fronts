using LastStand.Core;
using UnityEngine;

namespace LastStand.Abilities
{
    /// <summary>
    /// Пассив «метка»: атаки героя копят метки на цели. Каждая N-я атака по одной цели взрывает метки —
    /// дополнительный физический урон и замедление. Метки пропадают, если цель долго не бить.
    /// Работает там, где считается урон (одиночная игра / сервер); см. <see cref="RavenMarkRunner"/>.
    /// </summary>
    [CreateAssetMenu(menuName = "Last Stand/Abilities/Raven Mark (passive)", fileName = "Ability_RavenMark")]
    public sealed class RavenMarkPassive : PassiveAbility
    {
        [Header("Метки")]
        [Tooltip("Какая по счёту атака по одной цели взрывает метки.")]
        [Min(2)] public int hitsToDetonate = 4;
        [Tooltip("Сколько секунд метки живут без новых атак.")]
        public float markDuration = 5f;

        [Header("Взрыв меток (по уровням)")]
        public float[] bonusDamage = { 40f, 70f, 100f, 130f };
        public DamageType damageType = DamageType.Physical;
        public float[] slowDuration = { 1.5f };
        public StatusEffectData slow = new StatusEffectData { id = "raven_mark_slow", duration = 1.5f, moveSpeedPercent = -40f };

        [Header("Визуал")]
        public GameObject detonateVfx;

        public override void Attach(HeroAbilities owner, int slot)
        {
            var runner = owner.GetComponent<RavenMarkRunner>();
            if (runner == null)
                runner = owner.gameObject.AddComponent<RavenMarkRunner>();
            runner.Bind(this, owner, slot);
        }

        public override string GetTooltip(int level) =>
            $"{description}\n\nEvery {hitsToDetonate}th hit: +{CombatMath.ByLevel(bonusDamage, level):0} damage  ·  " +
            $"slow {-slow.moveSpeedPercent:0}% for {CombatMath.ByLevel(slowDuration, level):0.#}s";
    }
}
