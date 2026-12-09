using UnityEngine;

namespace LastStand.Abilities
{
    /// <summary>
    /// Пассивная способность: не применяется, а подключает к герою компонент, который работает сам
    /// (слушает атаки, касты и т. п.). Сила зависит от уровня слота; на уровне 0 компонент бездействует.
    /// HeroAbilities вызывает <see cref="Attach"/> при сборке слотов.
    /// </summary>
    public abstract class PassiveAbility : AbilityDefinition
    {
        private void Reset()
        {
            targeting = AbilityTargeting.Passive;
            manaCost = new[] { 0f };
            cooldown = new[] { 0f };
            castRange = new[] { 0f };
        }

        /// <summary>Подключить поведение к герою. Повторный вызов не должен добавлять второй компонент.</summary>
        public abstract void Attach(HeroAbilities owner, int slot);

        public sealed override void Execute(in AbilityCastContext context) { }
    }
}
