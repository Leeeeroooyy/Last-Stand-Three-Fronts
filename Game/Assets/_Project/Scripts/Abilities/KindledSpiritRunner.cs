using LastStand.Core;
using UnityEngine;

namespace LastStand.Abilities
{
    /// <summary>
    /// Поведение пассива <see cref="KindledSpiritPassive"/>: слушает касты героя (HeroAbilities.AbilityCast —
    /// приходит и на сервере, и у клиента при повторе каста), копит заряды и вешает эффект на героя.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class KindledSpiritRunner : MonoBehaviour
    {
        private KindledSpiritPassive def;
        private HeroAbilities abilities;
        private Unit unit;
        private int slot;
        private int stacks;
        private float expires;

        /// <summary>Текущее число зарядов (0, если время вышло).</summary>
        public int Stacks => Time.time <= expires && unit != null && unit.HasStatus(def.statusId) ? stacks : 0;

        public void Bind(KindledSpiritPassive passive, HeroAbilities owner, int abilitySlot)
        {
            if (abilities != null && abilities != owner)
                abilities.AbilityCast -= OnAbilityCast;
            def = passive;
            slot = abilitySlot;
            unit = owner.GetComponent<Unit>();
            if (abilities != owner)
            {
                abilities = owner;
                if (isActiveAndEnabled)
                    abilities.AbilityCast += OnAbilityCast;
            }
        }

        private void OnEnable()
        {
            if (abilities != null)
                abilities.AbilityCast += OnAbilityCast;
        }

        private void OnDisable()
        {
            if (abilities != null)
                abilities.AbilityCast -= OnAbilityCast;
        }

        private void OnAbilityCast(int castSlot)
        {
            if (def == null || unit == null || !unit.IsAlive || castSlot == slot)
                return;
            AbilitySlot own = abilities[slot];
            if (own.Definition != def || own.Level <= 0)
                return;

            float now = Time.time;
            stacks = now <= expires && unit.HasStatus(def.statusId) ? Mathf.Min(def.maxStacks, stacks + 1) : 1;
            expires = now + def.stackDuration;
            unit.AddStatus(def.ForStacks(own.Level, stacks), unit);
        }
    }
}
