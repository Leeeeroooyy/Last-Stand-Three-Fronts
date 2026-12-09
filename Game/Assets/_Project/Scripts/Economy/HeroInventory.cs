using System;
using System.Collections.Generic;
using LastStand.Core;
using LastStand.Heroes;
using LastStand.Map;
using UnityEngine;

namespace LastStand.Economy
{
    /// <summary>Слот инвентаря: предмет и число зарядов (у расходников).</summary>
    public sealed class InventorySlot
    {
        public ItemData Item;
        public int Charges;
        public bool IsEmpty => Item == null;
    }

    /// <summary>
    /// Инвентарь героя: 6 слотов, покупка/продажа у своей лавки или фонтана, использование расходников,
    /// пассивные прибавки предметов к характеристикам.
    /// </summary>
    [RequireComponent(typeof(Unit), typeof(HeroProgression))]
    [DisallowMultipleComponent]
    public sealed class HeroInventory : MonoBehaviour, IUnitStatSource
    {
        public const int SlotCount = 6;

        private struct Restore
        {
            public float HealthPerSecond;
            public float ManaPerSecond;
            public float Remaining;
        }

        private readonly InventorySlot[] slots = new InventorySlot[SlotCount];
        private readonly List<Restore> restores = new List<Restore>(4);
        private readonly List<Transform> shops = new List<Transform>(4);
        private Unit unit;
        private HeroProgression progression;
        private EconomySettings settings;

        public HeroProgression Progression => progression;
        public InventorySlot this[int index] => slots[index];
        public EconomySettings Settings => settings;

        public event Action<HeroInventory> Changed;
        /// <summary>Сообщение игроку (нет золота, нет места, далеко от лавки).</summary>
        public static event Action<HeroInventory, string> Message;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Message = null;

        /// <summary>Показать игроку сообщение магазина (интерфейс проверил покупку заранее и нашёл ошибку).</summary>
        public static void Notify(HeroInventory source, string message)
        {
            if (!string.IsNullOrEmpty(message))
                Message?.Invoke(source, message);
        }

        /// <summary>Почему нельзя продать предмет из слота (null — можно).</summary>
        public string SellError(int index)
        {
            if (index < 0 || index >= SlotCount || slots[index].IsEmpty) return "Nothing to sell";
            if (!InShopRange) return "Go to your shop or fountain to sell";
            return null;
        }

        /// <summary>Почему нельзя использовать предмет из слота (null — можно).</summary>
        public string UseError(int index)
        {
            if (index < 0 || index >= SlotCount || slots[index].IsEmpty) return "Empty slot";
            if (!slots[index].Item.IsConsumable) return "This item has no active use";
            if (!unit.IsAlive) return "Your hero is dead";
            return null;
        }

        private void Awake()
        {
            unit = GetComponent<Unit>();
            progression = GetComponent<HeroProgression>();
            for (int i = 0; i < SlotCount; i++)
                slots[i] = new InventorySlot();
        }

        private void OnDestroy()
        {
            if (unit != null) unit.RemoveStatSource(this);
        }

        /// <summary>Вызывать после того, как у героя задана команда (лавка ищется по стороне).</summary>
        public void Initialize(EconomySettings economy)
        {
            settings = economy ?? new EconomySettings();
            shops.Clear();
            foreach (MapStructure s in FindObjectsByType<MapStructure>())
                if ((s.Type == StructureType.Shop || s.Type == StructureType.Fountain) && s.Team == unit.Team)
                    shops.Add(s.transform);
            unit.AddStatSource(this);
            Changed?.Invoke(this);
        }

        // ---------- Лавка ----------

        /// <summary>Герой у своей лавки или фонтана (мёртвый герой покупает из фонтана).</summary>
        public bool InShopRange
        {
            get
            {
                if (!unit.IsAlive) return true;
                float range = settings != null ? settings.shopRange : 14f;
                for (int i = 0; i < shops.Count; i++)
                    if (shops[i] != null && CombatMath.FlatDistance(unit.Position, shops[i].position) <= range)
                        return true;
                return false;
            }
        }

        public bool HasFreeSlot(ItemData item)
        {
            if (item != null && item.teleportScroll)
                return true;
            for (int i = 0; i < SlotCount; i++)
                if (slots[i].IsEmpty || (item != null && item.IsConsumable && slots[i].Item == item))
                    return true;
            return false;
        }

        /// <summary>Почему нельзя купить предмет (null — можно).</summary>
        public string BuyError(ItemData item)
        {
            if (item == null) return "Unknown item";
            if (!InShopRange) return "Go to your shop or fountain to buy";
            if (progression.Gold < item.cost) return "Not enough gold";
            if (!HasFreeSlot(item)) return "Inventory is full";
            if (item.teleportScroll)
            {
                var tp = GetComponent<LastStand.Heroes.HeroTeleport>();
                if (tp == null) return "This hero can't use scrolls";
                return tp.AddError();
            }
            return null;
        }

        public bool TryBuy(ItemData item)
        {
            string error = BuyError(item);
            if (error != null)
            {
                Message?.Invoke(this, error);
                return false;
            }
            if (!progression.TrySpendGold(item.cost))
                return false;

            // Свиток телепортации — в свой слот.
            if (item.teleportScroll)
            {
                GetComponent<LastStand.Heroes.HeroTeleport>().AddCharges(Mathf.Max(1, item.chargesPerPurchase));
                Changed?.Invoke(this);
                return true;
            }

            int charges = Mathf.Max(1, item.chargesPerPurchase);
            int index = -1;
            if (item.IsConsumable)
                for (int i = 0; i < SlotCount && index < 0; i++)
                    if (slots[i].Item == item) index = i;
            for (int i = 0; i < SlotCount && index < 0; i++)
                if (slots[i].IsEmpty) index = i;

            if (slots[index].Item == item) slots[index].Charges += charges;
            else
            {
                slots[index].Item = item;
                slots[index].Charges = item.IsConsumable ? charges : 0;
            }
            OnInventoryChanged();
            return true;
        }

        public int SellPrice(int index)
        {
            InventorySlot slot = slots[index];
            if (slot.IsEmpty) return 0;
            float refund = settings != null ? settings.sellRefund : 0.5f;
            float units = slot.Item.IsConsumable
                ? slot.Charges / (float)Mathf.Max(1, slot.Item.chargesPerPurchase)
                : 1f;
            return Mathf.FloorToInt(slot.Item.cost * refund * units);
        }

        public bool TrySell(int index)
        {
            if (index < 0 || index >= SlotCount || slots[index].IsEmpty) return false;
            if (!InShopRange)
            {
                Message?.Invoke(this, "Go to your shop or fountain to sell");
                return false;
            }
            int price = SellPrice(index);
            slots[index].Item = null;
            slots[index].Charges = 0;
            progression.AddGold(price);
            OnInventoryChanged();
            return true;
        }

        // ---------- Использование ----------

        public bool TryUse(int index)
        {
            if (index < 0 || index >= SlotCount) return false;
            InventorySlot slot = slots[index];
            if (slot.IsEmpty) return false;
            if (!slot.Item.IsConsumable)
            {
                Message?.Invoke(this, "This item has no active use");
                return false;
            }
            if (!unit.IsAlive)
            {
                Message?.Invoke(this, "Your hero is dead");
                return false;
            }

            ItemData item = slot.Item;
            if (item.restoreDuration <= 0f)
            {
                unit.Heal(item.restoreHealth);
                unit.RestoreMana(item.restoreMana);
            }
            else
            {
                restores.Add(new Restore
                {
                    HealthPerSecond = item.restoreHealth / item.restoreDuration,
                    ManaPerSecond = item.restoreMana / item.restoreDuration,
                    Remaining = item.restoreDuration
                });
            }

            slot.Charges--;
            if (slot.Charges <= 0)
            {
                slot.Item = null;
                slot.Charges = 0;
            }
            OnInventoryChanged();
            return true;
        }

        /// <summary>Сейчас действует восстановление от расходника.</summary>
        public bool IsRestoring => restores.Count > 0;

        private void Update()
        {
            if (restores.Count == 0) return;
            if (!unit.IsAlive)
            {
                restores.Clear();
                return;
            }
            float dt = Time.deltaTime;
            for (int i = restores.Count - 1; i >= 0; i--)
            {
                Restore r = restores[i];
                float step = Mathf.Min(dt, r.Remaining);
                unit.Heal(r.HealthPerSecond * step);
                unit.RestoreMana(r.ManaPerSecond * step);
                r.Remaining -= dt;
                if (r.Remaining <= 0f) restores.RemoveAt(i);
                else restores[i] = r;
            }
        }

        // ---------- Сеть ----------

        /// <summary>Клиент сетевой игры: содержимое слотов с сервера (id предмета или пусто, заряды).</summary>
        public void ApplyNetworkSlots(string[] itemIds, int[] charges)
        {
            if (itemIds == null || charges == null)
                return;
            bool changed = false;
            for (int i = 0; i < SlotCount && i < itemIds.Length && i < charges.Length; i++)
            {
                ItemData item = string.IsNullOrEmpty(itemIds[i]) || settings == null ? null : settings.FindItem(itemIds[i]);
                if (slots[i].Item == item && slots[i].Charges == charges[i])
                    continue;
                slots[i].Item = item;
                slots[i].Charges = item != null ? charges[i] : 0;
                changed = true;
            }
            if (changed)
                OnInventoryChanged();
        }

        // ---------- Характеристики ----------

        public void AddStats(ref UnitStatBonus bonus)
        {
            for (int i = 0; i < SlotCount; i++)
            {
                ItemData item = slots[i].Item;
                if (item != null && !item.IsConsumable)
                    bonus.Add(item.stats);
            }
        }

        private void OnInventoryChanged()
        {
            unit.RefreshStats();
            Changed?.Invoke(this);
        }
    }
}
