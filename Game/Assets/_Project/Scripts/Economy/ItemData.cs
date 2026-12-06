using System;
using System.Text;
using LastStand.Core;
using UnityEngine;

namespace LastStand.Economy
{
    public enum ItemCategory
    {
        [Tooltip("Расходник: используется клавишей слота, может иметь несколько зарядов.")]
        Consumable = 0,
        [Tooltip("Базовый предмет.")]
        Basic = 1,
        [Tooltip("Дорогой предмет.")]
        Upgrade = 2
    }

    /// <summary>
    /// Предмет магазина. Список предметов лежит в MatchConfig (раздел Economy) — цены и прибавки
    /// меняются в одном ассете без кода.
    /// </summary>
    [Serializable]
    public sealed class ItemData
    {
        [Tooltip("Уникальный идентификатор (не меняется при переименовании).")]
        public string id = "item";
        public string displayName = "Item";
        [Tooltip("Короткая подпись в слоте инвентаря (до ~10 символов).")]
        public string shortName = "Item";
        [TextArea(1, 3)] public string description;
        public ItemCategory category = ItemCategory.Basic;
        [Min(0)] public int cost = 100;
        [Tooltip("Иконка (необязательно; без неё в слоте показывается короткая подпись).")]
        public Sprite icon;

        [Header("Пассивные прибавки (пока предмет в инвентаре)")]
        public UnitStatBonus stats;

        [Header("Расходник")]
        [Tooltip("Сколько здоровья восстанавливает за всё время действия.")]
        public float restoreHealth;
        [Tooltip("Сколько маны восстанавливает за всё время действия.")]
        public float restoreMana;
        [Tooltip("Время восстановления, с (0 — мгновенно).")]
        public float restoreDuration;
        [Tooltip("Сколько зарядов в одной покупке.")]
        [Min(1)] public int chargesPerPurchase = 1;

        [Header("Свиток телепортации")]
        [Tooltip("Покупка кладёт свиток в отдельный слот телепортации (не в инвентарь).")]
        public bool teleportScroll;

        public bool IsConsumable => category == ItemCategory.Consumable;

        /// <summary>Текст подсказки: описание, прибавки, эффект расходника.</summary>
        public string BuildTooltip()
        {
            var sb = new StringBuilder();
            stats.Describe(sb);
            if (restoreHealth > 0f || restoreMana > 0f)
            {
                if (sb.Length > 0) sb.Append('\n');
                sb.Append("Use: restores ");
                if (restoreHealth > 0f) sb.Append($"{restoreHealth:0} health");
                if (restoreHealth > 0f && restoreMana > 0f) sb.Append(" and ");
                if (restoreMana > 0f) sb.Append($"{restoreMana:0} mana");
                if (restoreDuration > 0f) sb.Append($" over {restoreDuration:0.#} s");
            }
            if (!string.IsNullOrEmpty(description))
            {
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(description);
            }
            return sb.ToString();
        }
    }
}
