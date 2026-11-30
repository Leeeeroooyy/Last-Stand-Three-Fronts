using System;
using System.Text;
using UnityEngine;

namespace LastStand.Core
{
    /// <summary>
    /// Прибавки к характеристикам юнита от уровня героя, предметов и т.п.
    /// Складываются в <see cref="Unit"/> поверх базовых характеристик и эффектов.
    /// </summary>
    [Serializable]
    public struct UnitStatBonus
    {
        [Tooltip("Максимальное здоровье.")] public float maxHealth;
        [Tooltip("Максимальная мана.")] public float maxMana;
        [Tooltip("Регенерация здоровья, ед/с.")] public float healthRegen;
        [Tooltip("Регенерация маны, ед/с.")] public float manaRegen;
        public float armor;
        [Range(0f, 1f), Tooltip("Доля поглощаемого магического урона (складывается мультипликативно).")]
        public float magicResist;
        [Tooltip("Урон атаки.")] public float damage;
        [Tooltip("Скорость атаки (100 = базовая).")] public float attackSpeed;
        [Tooltip("Скорость бега, %.")] public float moveSpeedPercent;
        [Tooltip("Урон атаки, % (множитель поверх базового и бонусного урона; может быть отрицательным).")]
        public float damagePercent;

        public void Add(in UnitStatBonus other)
        {
            maxHealth += other.maxHealth;
            maxMana += other.maxMana;
            healthRegen += other.healthRegen;
            manaRegen += other.manaRegen;
            armor += other.armor;
            // Сопротивления не складываются линейно: 1 − (1 − a)(1 − b).
            magicResist = 1f - (1f - magicResist) * (1f - Mathf.Clamp01(other.magicResist));
            damage += other.damage;
            attackSpeed += other.attackSpeed;
            moveSpeedPercent += other.moveSpeedPercent;
            damagePercent += other.damagePercent;
        }

        public bool IsEmpty =>
            maxHealth == 0f && maxMana == 0f && healthRegen == 0f && manaRegen == 0f && armor == 0f &&
            magicResist == 0f && damage == 0f && attackSpeed == 0f && moveSpeedPercent == 0f && damagePercent == 0f;

        /// <summary>Строки вида «+18 Damage» для подсказок (по одной на строку).</summary>
        public void Describe(StringBuilder sb)
        {
            Line(sb, damage, "Damage");
            Line(sb, attackSpeed, "Attack Speed");
            Line(sb, armor, "Armor");
            Line(sb, maxHealth, "Health");
            Line(sb, maxMana, "Mana");
            Line(sb, healthRegen, "Health Regen");
            Line(sb, manaRegen, "Mana Regen");
            if (magicResist != 0f) Append(sb, $"+{magicResist * 100f:0}% Magic Resistance");
            if (moveSpeedPercent != 0f) Append(sb, $"+{moveSpeedPercent:0}% Move Speed");
            if (damagePercent != 0f) Append(sb, $"{(damagePercent > 0f ? "+" : "")}{damagePercent:0}% Damage");
        }

        private static void Line(StringBuilder sb, float value, string label)
        {
            if (value == 0f) return;
            string number = Mathf.Approximately(value, Mathf.Round(value)) ? value.ToString("0") : value.ToString("0.#");
            Append(sb, $"{(value > 0f ? "+" : "")}{number} {label}");
        }

        private static void Append(StringBuilder sb, string text)
        {
            if (sb.Length > 0) sb.Append('\n');
            sb.Append(text);
        }
    }

    /// <summary>Источник прибавок к характеристикам (уровень героя, инвентарь).</summary>
    public interface IUnitStatSource
    {
        void AddStats(ref UnitStatBonus bonus);
    }
}
