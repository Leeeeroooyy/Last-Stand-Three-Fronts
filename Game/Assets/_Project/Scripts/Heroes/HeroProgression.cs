using System;
using System.Collections.Generic;
using LastStand.Abilities;
using LastStand.Core;
using LastStand.Economy;
using UnityEngine;

namespace LastStand.Heroes
{
    /// <summary>
    /// Прогресс героя в матче: золото, опыт, уровень, очки способностей и рост характеристик за уровень.
    /// Добавляется герою при инициализации (<see cref="Hero.Initialize"/>), числа — из MatchConfig.economy.
    /// </summary>
    [RequireComponent(typeof(Unit))]
    [DisallowMultipleComponent]
    public sealed class HeroProgression : MonoBehaviour, IUnitStatSource
    {
        private static readonly List<HeroProgression> active = new List<HeroProgression>(8);

        private Unit unit;
        private HeroAbilities abilities;
        private EconomySettings settings;
        private HeroGrowth growth;

        /// <summary>Все герои с прогрессом на сцене (для наград и пассивного золота).</summary>
        public static IReadOnlyList<HeroProgression> Active => active;

        public Unit Unit => unit;
        public int Level { get; private set; } = 1;
        /// <summary>Суммарный опыт с начала матча.</summary>
        public float Xp { get; private set; }
        public int Gold { get; private set; }
        public int SkillPoints { get; private set; }
        public int MaxLevel => settings != null ? settings.MaxLevel : 1;
        public bool IsMaxLevel => Level >= MaxLevel;

        /// <summary>Опыт внутри текущего уровня и сколько нужно до следующего.</summary>
        public float XpIntoLevel => IsMaxLevel ? 0f : Xp - settings.XpForLevel(Level);
        public float XpLevelSpan => IsMaxLevel ? 1f : Mathf.Max(1f, settings.XpForLevel(Level + 1) - settings.XpForLevel(Level));
        public float LevelProgress => IsMaxLevel ? 1f : Mathf.Clamp01(XpIntoLevel / XpLevelSpan);

        /// <summary>Изменились золото, опыт, уровень или очки способностей.</summary>
        public event Action<HeroProgression> Changed;
        public event Action<HeroProgression, int> LeveledUp;
        /// <summary>Получено золото: (герой, сумма, мир-позиция источника или null для пассивного дохода).</summary>
        public event Action<HeroProgression, int, Vector3?> GoldGained;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => active.Clear();

        private void Awake()
        {
            unit = GetComponent<Unit>();
            abilities = GetComponent<HeroAbilities>();
        }

        private void OnEnable()
        {
            if (!active.Contains(this)) active.Add(this);
        }

        private void OnDisable() => active.Remove(this);

        private void OnDestroy()
        {
            if (unit != null) unit.RemoveStatSource(this);
        }

        /// <summary>Начальное состояние: уровень 1, стартовое золото, 1 очко способностей, способности не изучены.</summary>
        public void Initialize(HeroDefinition definition, EconomySettings economy)
        {
            settings = economy ?? new EconomySettings();
            growth = definition != null && definition.growth != null ? definition.growth : new HeroGrowth();
            Level = 1;
            Xp = 0f;
            Gold = settings.startingGold;
            SkillPoints = 1;

            if (abilities == null) abilities = GetComponent<HeroAbilities>();
            if (abilities != null)
                for (int i = 0; i < abilities.Count; i++)
                    abilities[i].Level = 0;

            unit.AddStatSource(this);
            unit.RefreshStats();
            Changed?.Invoke(this);
        }

        // ---------- Золото ----------

        public void AddGold(int amount, Vector3? source = null)
        {
            if (amount <= 0) return;
            Gold += amount;
            GoldGained?.Invoke(this, amount, source);
            AnyGoldGained?.Invoke(this, amount, source);
            Changed?.Invoke(this);
        }

        public bool TrySpendGold(int amount)
        {
            if (amount < 0 || Gold < amount) return false;
            Gold -= amount;
            Changed?.Invoke(this);
            return true;
        }

        // ---------- Опыт и уровни ----------

        public void AddXp(float amount)
        {
            if (amount <= 0f || settings == null || IsMaxLevel) return;
            Xp += amount;
            int before = Level;
            while (Level < MaxLevel && Xp >= settings.XpForLevel(Level + 1))
            {
                Level++;
                SkillPoints++;
            }
            if (Level >= MaxLevel)
                Xp = Mathf.Min(Xp, settings.XpForLevel(MaxLevel));

            if (Level != before)
            {
                unit.RefreshStats();
                LeveledUp?.Invoke(this, Level);
            }
            Changed?.Invoke(this);
        }

        /// <summary>Поднять уровень (читы, тесты): добавляет ровно столько опыта, сколько нужно.</summary>
        public void GrantLevel()
        {
            if (IsMaxLevel) return;
            AddXp(settings.XpForLevel(Level + 1) - Xp + 0.01f);
        }

        // ---------- Способности ----------

        /// <summary>Минимальный уровень героя для изучения следующего уровня способности.</summary>
        public int RequiredHeroLevel(int slotIndex)
        {
            if (abilities == null) return int.MaxValue;
            AbilitySlot slot = abilities[slotIndex];
            if (slot.Definition == null) return int.MaxValue;
            int next = slot.Level + 1;
            if (slot.Definition.isUltimate)
            {
                int[] levels = settings != null ? settings.ultimateLevels : null;
                if (levels == null || levels.Length == 0) return 6 * next;
                return levels[Mathf.Clamp(next - 1, 0, levels.Length - 1)];
            }
            // Обычная способность: уровень n доступен с уровня героя 2n − 1 (1, 3, 5, 7).
            return 2 * next - 1;
        }

        public bool CanLevelAbility(int slotIndex) => LevelAbilityError(slotIndex) == null;

        /// <summary>Причина, по которой нельзя изучить способность (null — можно).</summary>
        public string LevelAbilityError(int slotIndex)
        {
            if (abilities == null || slotIndex < 0 || slotIndex >= abilities.Count) return "No ability";
            AbilitySlot slot = abilities[slotIndex];
            if (slot.Definition == null) return "No ability";
            if (slot.Level >= slot.Definition.maxLevel) return "Ability is at max level";
            if (SkillPoints <= 0) return "No skill points";
            int required = RequiredHeroLevel(slotIndex);
            if (Level < required) return $"Requires hero level {required}";
            return null;
        }

        public bool TryLevelAbility(int slotIndex)
        {
            if (!CanLevelAbility(slotIndex)) return false;
            abilities[slotIndex].Level++;
            SkillPoints--;
            Changed?.Invoke(this);
            return true;
        }

        // ---------- Сеть ----------

        /// <summary>
        /// Клиент сетевой игры: состояние героя с сервера. gold &lt; 0 — золото не передано (чужой герой).
        /// Вызывает те же события, что и обычная игра (уровень, золото), чтобы HUD и эффекты сработали.
        /// </summary>
        /// <summary>Любой герой получил золото (сколько, откуда; без точки — пассивное). Сервер сообщает клиентам.</summary>
        public static event Action<HeroProgression, int, Vector3?> AnyGoldGained;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticEvents() => AnyGoldGained = null;

        /// <summary>Сетевая копия: показать «+N» за добивание или награду (само золото приходит состоянием героя).</summary>
        public void ShowRemoteGold(int amount, Vector3 source)
        {
            if (amount > 0)
                GoldGained?.Invoke(this, amount, source);
        }

        public void ApplyNetworkState(int level, float xp, int gold, int skillPoints)
        {
            bool changed = false;
            int before = Level;
            if (level != Level || !Mathf.Approximately(xp, Xp) || skillPoints != SkillPoints)
            {
                Level = Mathf.Max(1, level);
                Xp = Mathf.Max(0f, xp);
                SkillPoints = Mathf.Max(0, skillPoints);
                changed = true;
            }
            if (gold >= 0 && gold != Gold)
            {
                int gained = gold - Gold;
                Gold = gold;
                changed = true;
                if (gained > 0)
                    GoldGained?.Invoke(this, gained, null);
            }
            if (Level != before)
            {
                unit.RefreshStats();
                if (Level > before)
                    LeveledUp?.Invoke(this, Level);
            }
            if (changed)
                Changed?.Invoke(this);
        }

        // ---------- Рост характеристик ----------

        public void AddStats(ref UnitStatBonus bonus)
        {
            if (growth == null) return;
            int n = Level - 1;
            if (n <= 0) return;
            bonus.maxHealth += growth.health * n;
            bonus.maxMana += growth.mana * n;
            bonus.damage += growth.damage * n;
            bonus.armor += growth.armor * n;
            bonus.attackSpeed += growth.attackSpeed * n;
            bonus.healthRegen += growth.healthRegen * n;
            bonus.manaRegen += growth.manaRegen * n;
        }
    }
}
