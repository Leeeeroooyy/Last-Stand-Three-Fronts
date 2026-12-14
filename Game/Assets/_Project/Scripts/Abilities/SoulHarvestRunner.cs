using System;
using LastStand.Core;
using UnityEngine;

namespace LastStand.Abilities
{
    /// <summary>
    /// Поведение пассива <see cref="SoulHarvestPassive"/> на герое: считает души и даёт за них урон атаки.
    /// Слушает Unit.AnyDied — смерть приходит и на сервере, и у клиента (по событию сервера), поэтому копия героя
    /// у клиента считает души так же и показывает тот же урон. Урон по врагам всё равно считает только сервер.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class SoulHarvestRunner : MonoBehaviour, IUnitStatSource
    {
        private SoulHarvestPassive def;
        private HeroAbilities abilities;
        private Unit unit;
        private int slot;
        private int souls;
        private int lastLevel;
        private bool registered;
        private bool subscribed;

        /// <summary>Число душ изменилось (новое число).</summary>
        public event Action<int> SoulsChanged;

        /// <summary>Текущее число душ (0, пока пассив не изучен).</summary>
        public int Souls => Level > 0 ? souls : 0;

        private int Level => abilities != null && def != null && abilities[slot].Definition == def ? abilities[slot].Level : 0;

        public void Bind(SoulHarvestPassive passive, HeroAbilities owner, int abilitySlot)
        {
            def = passive;
            abilities = owner;
            slot = abilitySlot;
            unit = owner.GetComponent<Unit>();
            Subscribe();
        }

        private void OnEnable() => Subscribe();

        private void OnDisable()
        {
            if (subscribed)
                Unit.AnyDied -= OnAnyDied;
            subscribed = false;
            if (registered && unit != null)
                unit.RemoveStatSource(this);
            registered = false;
        }

        private void Subscribe()
        {
            if (unit == null || def == null || !isActiveAndEnabled)
                return;
            if (!subscribed)
            {
                Unit.AnyDied += OnAnyDied;
                subscribed = true;
            }
            if (!registered)
            {
                unit.AddStatSource(this);
                registered = true;
            }
        }

        private void Update()
        {
            // Новый уровень пассива — другой урон за душу и предел душ.
            int level = Level;
            if (level == lastLevel || unit == null)
                return;
            lastLevel = level;
            if (level > 0)
                souls = Mathf.Min(souls, def.MaxSouls(level));
            unit.RefreshStats();
            SoulsChanged?.Invoke(Souls);
        }

        private void OnAnyDied(Unit victim, Unit killer)
        {
            if (unit == null || def == null || victim == null)
                return;
            if (victim == unit)
            {
                SetSouls(Mathf.FloorToInt(souls * (1f - def.lossOnDeath)));
                return;
            }
            int level = Level;
            if (level <= 0 || !unit.IsAlive || victim.IsStructure || !CombatMath.IsEnemy(unit.Team, victim.Team))
                return;
            if (killer != unit && CombatMath.FlatDistance(unit.Position, victim.Position) > def.collectRadius)
                return;

            int before = souls;
            SetSouls(Mathf.Min(def.MaxSouls(level), souls + (victim.IsHero ? def.heroSouls : 1)));
            if (souls > before && def.gainVfx != null)
                VfxPool.Spawn(def.gainVfx, unit.HitPosition, Quaternion.identity);
        }

        private void SetSouls(int value)
        {
            value = Mathf.Max(0, value);
            if (value == souls)
                return;
            souls = value;
            unit.RefreshStats();
            SoulsChanged?.Invoke(Souls);
        }

        public void AddStats(ref UnitStatBonus bonus)
        {
            int level = Level;
            if (def != null && level > 0 && souls > 0)
                bonus.damage += souls * CombatMath.ByLevel(def.damagePerSoul, level);
        }
    }
}
