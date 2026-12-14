using LastStand.Core;
using UnityEngine;

namespace LastStand.Abilities
{
    /// <summary>
    /// Пассив «несломленный»: чем меньше у героя здоровья, тем больше брони и регенерации здоровья.
    /// Полная прибавка — при здоровье fullBonusAtHealth и ниже. Поведение — <see cref="UnbrokenRunner"/>.
    /// </summary>
    [CreateAssetMenu(menuName = "Last Stand/Abilities/Unbroken (passive)", fileName = "Ability_Unbroken")]
    public sealed class UnbrokenPassive : PassiveAbility
    {
        [Header("Прибавка при низком здоровье (по уровням)")]
        public float[] maxArmor = { 4f, 6f, 8f, 10f };
        [Tooltip("Регенерация здоровья, ед/с.")]
        public float[] maxHealthRegen = { 6f, 10f, 14f, 18f };
        [Tooltip("Доля здоровья, при которой прибавка максимальна (между ней и полным здоровьем — линейно).")]
        [Range(0f, 1f)] public float fullBonusAtHealth = 0.2f;

        public override void Attach(HeroAbilities owner, int slot)
        {
            var runner = owner.GetComponent<UnbrokenRunner>();
            if (runner == null)
                runner = owner.gameObject.AddComponent<UnbrokenRunner>();
            runner.Bind(this, owner, slot);
        }

        /// <summary>Сила прибавки 0…1 при доле здоровья healthFraction.</summary>
        public float Strength(float healthFraction)
        {
            float missing = 1f - Mathf.Clamp01(healthFraction);
            float full = Mathf.Max(0.01f, 1f - fullBonusAtHealth);
            return Mathf.Clamp01(missing / full);
        }

        public override string GetTooltip(int level) =>
            $"{description}\n\nUp to +{CombatMath.ByLevel(maxArmor, level):0} armor  ·  up to +{CombatMath.ByLevel(maxHealthRegen, level):0} health regen/s  ·  " +
            $"full bonus at {fullBonusAtHealth * 100f:0}% health";
    }
}
