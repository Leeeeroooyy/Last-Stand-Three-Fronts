using LastStand.Core;
using UnityEngine;

namespace LastStand.Abilities
{
    /// <summary>
    /// Поведение пассива <see cref="UnbrokenPassive"/>: источник прибавок к броне и регенерации, зависящих от здоровья героя.
    /// Здоровье проверяется несколько раз в секунду, характеристики пересчитываются при заметном изменении.
    /// Работает и на сервере, и на копии клиента (здоровье копии приходит с сервера), поэтому числа в HUD совпадают.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class UnbrokenRunner : MonoBehaviour, IUnitStatSource
    {
        private const float CheckInterval = 0.2f;
        /// <summary>Шаг силы прибавки: пересчёт характеристик не чаще, чем на 5 % изменения.</summary>
        private const float Step = 0.05f;

        private UnbrokenPassive def;
        private HeroAbilities abilities;
        private Unit unit;
        private int slot;
        private bool registered;
        private float strength;
        private int lastLevel;
        private float nextCheck;

        public void Bind(UnbrokenPassive passive, HeroAbilities owner, int abilitySlot)
        {
            def = passive;
            abilities = owner;
            slot = abilitySlot;
            unit = owner.GetComponent<Unit>();
            Register();
        }

        private int Level => abilities != null && def != null && abilities[slot].Definition == def ? abilities[slot].Level : 0;

        private void OnEnable() => Register();

        private void OnDisable()
        {
            if (registered && unit != null)
                unit.RemoveStatSource(this);
            registered = false;
        }

        private void Register()
        {
            if (registered || unit == null || def == null || !isActiveAndEnabled)
                return;
            registered = true;
            unit.AddStatSource(this);
        }

        private void Update()
        {
            if (unit == null || def == null || Time.time < nextCheck)
                return;
            nextCheck = Time.time + CheckInterval;
            int level = Level;
            float s = unit.IsAlive && level > 0 ? Mathf.Round(def.Strength(unit.HealthFraction) / Step) * Step : 0f;
            if (Mathf.Approximately(s, strength) && level == lastLevel)
                return;
            strength = s;
            lastLevel = level;
            unit.RefreshStats();
        }

        public void AddStats(ref UnitStatBonus bonus)
        {
            int level = Level;
            if (def == null || level <= 0 || strength <= 0f)
                return;
            bonus.armor += CombatMath.ByLevel(def.maxArmor, level) * strength;
            bonus.healthRegen += CombatMath.ByLevel(def.maxHealthRegen, level) * strength;
        }
    }
}
