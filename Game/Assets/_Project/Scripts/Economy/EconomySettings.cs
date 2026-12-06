using System;
using System.Collections.Generic;
using LastStand.Core;
using UnityEngine;

namespace LastStand.Economy
{
    /// <summary>
    /// Числа экономики матча: золото, опыт, уровни, магазин. Хранится в MatchConfig (раздел Economy).
    /// Значения по умолчанию — ориентир Dota 2, пересчитанный под 3 vs 3 и метры.
    /// </summary>
    [Serializable]
    public sealed class EconomySettings
    {
        [Header("Золото")]
        [Min(0)] public int startingGold = 600;
        [Tooltip("Пассивное золото каждому герою, ед/с (во время матча).")]
        public float passiveGoldPerSecond = 1.5f;
        [Tooltip("Золото убийце героя: база + за каждый уровень жертвы.")]
        public int heroKillGoldBase = 110;
        public int heroKillGoldPerLevel = 8;
        [Tooltip("Золото каждому герою команды за разрушенную вражескую башню.")]
        public int towerTeamGold = 120;
        [Tooltip("Золото каждому герою команды за разрушенные вражеские казармы.")]
        public int barracksTeamGold = 100;

        [Header("Опыт")]
        [Tooltip("Опыт за смерть врага делится между вражескими героями в этом радиусе, м.")]
        public float xpShareRange = 18f;
        [Tooltip("Опыт за убийство героя: база + за каждый уровень жертвы (делится между героями рядом).")]
        public int heroKillXpBase = 100;
        public int heroKillXpPerLevel = 30;
        [Tooltip("Суммарный опыт для достижения уровня (индекс 0 = уровень 1). Длина массива = максимальный уровень.")]
        public int[] xpToLevel =
        {
            0, 240, 640, 1160, 1760, 2440, 3200, 4000, 4900, 5900,
            7000, 8200, 9500, 10900, 12400, 14000, 15700, 17500, 19400, 21400,
            23600, 26000, 28600, 31400, 34400
        };

        [Header("Способности")]
        [Tooltip("Уровни героя, на которых открываются уровни ультимейта.")]
        public int[] ultimateLevels = { 6, 12, 18 };

        [Header("Магазин")]
        [Tooltip("Покупать и продавать можно в этом радиусе от своей лавки или фонтана, м.")]
        public float shopRange = 14f;
        [Range(0f, 1f), Tooltip("Доля цены, которая возвращается при продаже.")]
        public float sellRefund = 0.5f;
        public List<ItemData> shopItems = DefaultItems();

        [Header("Свиток телепортации (отдельный слот, клавиша T)")]
        public int startingTeleportScrolls = 1;
        public int maxTeleportScrolls = 3;
        [Tooltip("Время канала перед телепортом, с.")]
        public float teleportChannel = 3f;
        [Tooltip("Перезарядка после телепорта, с.")]
        public float teleportCooldown = 80f;
        public GameObject teleportChannelVfx;
        public GameObject teleportDestinationVfx;
        public GameObject teleportArriveVfx;
        [Tooltip("Метка над союзными башнями во время выбора точки.")]
        public GameObject teleportMarkerVfx;

        public int MaxLevel => xpToLevel != null && xpToLevel.Length > 0 ? xpToLevel.Length : 1;

        /// <summary>Суммарный опыт, нужный для уровня level (с 1).</summary>
        public int XpForLevel(int level)
        {
            if (xpToLevel == null || xpToLevel.Length == 0) return 0;
            return xpToLevel[Mathf.Clamp(level - 1, 0, xpToLevel.Length - 1)];
        }

        public ItemData FindItem(string id)
        {
            if (shopItems == null) return null;
            for (int i = 0; i < shopItems.Count; i++)
                if (shopItems[i] != null && shopItems[i].id == id)
                    return shopItems[i];
            return null;
        }

        /// <summary>Стартовый ассортимент. Названия и числа — заготовка для балансировки.</summary>
        public const string TeleportScrollId = "tp_scroll";

        public static ItemData TeleportScrollItem() => new ItemData
        {
            id = TeleportScrollId, displayName = "Town Portal Scroll", shortName = "TP", category = ItemCategory.Consumable,
            cost = 90, teleportScroll = true,
            description = "Channel for 3 s, then teleport to the allied tower closest to the chosen point (or the fountain). " +
                          "Kept in its own slot (T), up to 3. Any order interrupts the channel."
        };

        public static List<ItemData> DefaultItems() => new List<ItemData>
        {
            // ---- Расходники ----
            TeleportScrollItem(),
            new ItemData
            {
                id = "healing_draught", displayName = "Healing Draught", shortName = "Heal", category = ItemCategory.Consumable,
                cost = 100, restoreHealth = 400f, restoreDuration = 8f,
                description = "A bitter brew from the shrine herbalists."
            },
            new ItemData
            {
                id = "mana_flask", displayName = "Mana Flask", shortName = "Mana", category = ItemCategory.Consumable,
                cost = 90, restoreMana = 220f, restoreDuration = 6f,
                description = "Distilled starlight. Tastes of copper."
            },
            // ---- Базовые ----
            new ItemData
            {
                id = "iron_buckler", displayName = "Iron Buckler", shortName = "Buckler", cost = 450,
                stats = new UnitStatBonus { armor = 4f }
            },
            new ItemData
            {
                id = "vital_stone", displayName = "Vital Stone", shortName = "Vital", cost = 450,
                stats = new UnitStatBonus { maxHealth = 220f }
            },
            new ItemData
            {
                id = "arcane_crystal", displayName = "Arcane Crystal", shortName = "Crystal", cost = 450,
                stats = new UnitStatBonus { maxMana = 160f, manaRegen = 1f }
            },
            new ItemData
            {
                id = "quick_gloves", displayName = "Quick Gloves", shortName = "Gloves", cost = 450,
                stats = new UnitStatBonus { attackSpeed = 20f }
            },
            new ItemData
            {
                id = "wayfarer_boots", displayName = "Wayfarer Boots", shortName = "Boots", cost = 500,
                stats = new UnitStatBonus { moveSpeedPercent = 12f }
            },
            new ItemData
            {
                id = "ring_of_vigor", displayName = "Ring of Vigor", shortName = "Vigor", cost = 700,
                stats = new UnitStatBonus { healthRegen = 6f }
            },
            new ItemData
            {
                id = "warden_cloak", displayName = "Warden Cloak", shortName = "Cloak", cost = 550,
                stats = new UnitStatBonus { magicResist = 0.15f }
            },
            new ItemData
            {
                id = "broadblade", displayName = "Broadblade", shortName = "Blade", cost = 1000,
                stats = new UnitStatBonus { damage = 18f }
            },
            // ---- Дорогие ----
            new ItemData
            {
                id = "swift_treads", displayName = "Swift Treads", shortName = "Treads", category = ItemCategory.Upgrade,
                cost = 1400, stats = new UnitStatBonus { moveSpeedPercent = 18f, attackSpeed = 25f }
            },
            new ItemData
            {
                id = "bastion_plate", displayName = "Bastion Plate", shortName = "Plate", category = ItemCategory.Upgrade,
                cost = 2500, stats = new UnitStatBonus { armor = 10f, maxHealth = 250f }
            },
            new ItemData
            {
                id = "sunforged_edge", displayName = "Sunforged Edge", shortName = "Sunedge", category = ItemCategory.Upgrade,
                cost = 3000, stats = new UnitStatBonus { damage = 45f, attackSpeed = 30f }
            },
            new ItemData
            {
                id = "astral_mantle", displayName = "Astral Mantle", shortName = "Mantle", category = ItemCategory.Upgrade,
                cost = 2600, stats = new UnitStatBonus { maxMana = 350f, manaRegen = 3f, magicResist = 0.2f }
            },
        };
    }
}
