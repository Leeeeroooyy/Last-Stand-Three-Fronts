using System.Collections.Generic;
using System.Text;
using LastStand.Abilities;
using LastStand.Audio;
using LastStand.Controls;
using LastStand.Core;
using LastStand.Economy;
using LastStand.Heroes;
using LastStand.Match;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace LastStand.UI
{
    /// <summary>
    /// Интерфейс экономики героя игрока: уровень и опыт, очки умений, золото, инвентарь (6 слотов),
    /// окно магазина (B), всплывающее золото за добивания. Строится кодом поверх HUD в стиле UiTheme,
    /// поэтому не требует пересборки HUD.prefab.
    /// Управление: B — магазин; 1–6 — использовать предмет; ПКМ по предмету — продать (у лавки).
    /// </summary>
    public sealed class EconomyHudView : MonoBehaviour
    {
        private const float PurseWidth = 312f;
        private const float PurseHeight = 236f;
        private const float Margin = 18f;

        private static readonly Color PanelColor = new Color(0.055f, 0.07f, 0.11f, 0.9f);
        private static readonly Color SlotColor = new Color(0.1f, 0.12f, 0.18f, 0.95f);
        private static readonly Color RowHover = new Color(0.17f, 0.19f, 0.27f, 0.95f);
        private static readonly Color Dim = new Color(1f, 1f, 1f, 0.38f);

        private UiTheme theme;
        private EconomySettings settings;
        private TMP_FontAsset titleFont;
        private TMP_FontAsset bodyFont;
        private Color gold, goldLight, goldDim, cream, muted;

        private Canvas canvas;
        private RectTransform root;
        private CanvasGroup group;

        // Кошелёк
        private TMP_Text levelText;
        private TMP_Text skillText;
        private RectTransform xpFill;
        private TMP_Text xpText;
        private TMP_Text goldText;
        private readonly SlotWidget[] slotWidgets = new SlotWidget[HeroInventory.SlotCount];
        private TMP_Text shopButtonLabel;
        private TMP_Text shopHints;

        // Подсказка
        private RectTransform tooltip;
        private TMP_Text tooltipTitle;
        private TMP_Text tooltipBody;
        private TMP_Text tooltipHint;
        private int tooltipSlot = -1;

        // Магазин
        private RectTransform shop;
        private TMP_Text shopStatus;
        private Image shopStatusBack;
        private TMP_Text shopGold;
        private readonly List<ShopTile> shopTiles = new List<ShopTile>();
        private readonly List<(Button button, TMP_Text label, ShopFilter filter)> shopTabs =
            new List<(Button, TMP_Text, ShopFilter)>();
        private ShopFilter shopFilter = ShopFilter.All;
        private ItemData selectedItem;
        private ItemData hoveredItem;
        private float lastClickTime;
        private ItemData lastClickItem;

        // Карточка предмета в магазине
        private Image detailIcon;
        private TMP_Text detailIconText;
        private TMP_Text detailName;
        private TMP_Text detailTag;
        private TMP_Text detailCost;
        private TMP_Text detailBody;
        private TMP_Text detailReason;
        private Button buyButton;
        private TMP_Text buyLabel;

        // Всплывающие надписи
        private readonly List<Popup> popups = new List<Popup>();

        private Unit hero;
        private HeroProgression progression;
        private HeroInventory inventory;
        private HeroTeleport teleport;

        // Слот свитка телепортации (слева от кошелька)
        private const int TeleportTooltip = -2;
        private RectTransform tpSlot;
        private Image tpBackground;
        private Image tpIcon;
        private Image tpCooldown;
        private Image tpChannel;
        private TMP_Text tpCharges;
        private TMP_Text tpKey;
        private TMP_Text tpCooldownText;
        private bool dirty = true;
        private float nextRangeCheck;
        private bool lastInRange;

        // =====================================================================

        /// <summary>Создать интерфейс поверх HUD (вызывает бутстрап матча).</summary>
        public static EconomyHudView Attach(EconomySettings settings)
        {
            var hud = FindAnyObjectByType<HeroHudView>();
            Canvas canvas = hud != null ? hud.GetComponentInParent<Canvas>() : FindAnyObjectByType<Canvas>();
            if (canvas == null)
            {
                Debug.LogWarning("[Economy] Нет Canvas HUD — интерфейс экономики не создан.");
                return null;
            }
            canvas = canvas.rootCanvas;
            var existing = canvas.GetComponentInChildren<EconomyHudView>(true);
            if (existing != null)
                return existing;

            var go = new GameObject("Economy HUD", typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(canvas.transform, false);
            Stretch(rt);
            var view = go.AddComponent<EconomyHudView>();
            view.Build(canvas, hud != null ? hud.Theme : null, settings);
            return view;
        }

        private void Build(Canvas targetCanvas, UiTheme uiTheme, EconomySettings economy)
        {
            canvas = targetCanvas;
            theme = uiTheme;
            settings = economy ?? new EconomySettings();
            titleFont = theme != null ? theme.titleFont : null;
            bodyFont = theme != null ? theme.bodyFont : titleFont;
            gold = theme != null ? theme.gold : new Color(0.914f, 0.773f, 0.51f);
            goldLight = theme != null ? theme.goldLight : new Color(0.988f, 0.898f, 0.69f);
            goldDim = theme != null ? theme.goldDim : new Color(0.66f, 0.5f, 0.27f);
            cream = theme != null ? theme.cream : new Color(0.933f, 0.878f, 0.761f);
            muted = theme != null ? theme.textMuted : new Color(0.66f, 0.71f, 0.78f);

            root = (RectTransform)transform;
            group = gameObject.AddComponent<CanvasGroup>();
            group.alpha = 0f;

            BuildPurse();
            BuildTooltip();
            BuildShop();
            shop.gameObject.SetActive(false);
            tooltip.gameObject.SetActive(false);
        }

        // ---------------- Кошелёк: уровень, опыт, золото, инвентарь ----------------

        private void BuildPurse()
        {
            RectTransform purse = Panel("Purse", root, PanelColor, true);
            Place(purse, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-Margin, Margin), new Vector2(PurseWidth, PurseHeight));

            levelText = Label(purse, "Level", "LEVEL 1", 20f, goldLight, titleFont, TextAlignmentOptions.Left);
            PlaceTop(levelText.rectTransform, 12f, 8f, 150f, 26f);

            skillText = Label(purse, "SkillPoints", "", 13f, gold, bodyFont, TextAlignmentOptions.Right);
            PlaceTop(skillText.rectTransform, PurseWidth - 12f - 170f, 12f, 170f, 20f);

            RectTransform xpBack = Panel("XpBar", purse, new Color(0.03f, 0.04f, 0.07f, 1f), false);
            PlaceTop(xpBack, 12f, 38f, PurseWidth - 24f, 8f);
            xpFill = Panel("Fill", xpBack, gold, false);
            xpFill.anchorMin = Vector2.zero;
            xpFill.anchorMax = new Vector2(0f, 1f);
            xpFill.offsetMin = xpFill.offsetMax = Vector2.zero;

            xpText = Label(purse, "Xp", "0 / 240 XP", 12f, muted, bodyFont, TextAlignmentOptions.Right);
            PlaceTop(xpText.rectTransform, 12f, 48f, PurseWidth - 24f, 18f);

            TMP_Text goldCaption = Label(purse, "GoldCaption", "GOLD", 12f, muted, bodyFont, TextAlignmentOptions.Left);
            PlaceTop(goldCaption.rectTransform, 12f, 66f, 60f, 16f);
            goldText = Label(purse, "Gold", "0", 28f, gold, titleFont, TextAlignmentOptions.Left);
            PlaceTop(goldText.rectTransform, 12f, 78f, 150f, 30f);

            Button shopButton = MakeButton(purse, "ShopButton", $"SHOP   {KeyBindings.Short(GameAction.Shop)}", out shopButtonLabel);
            PlaceTop((RectTransform)shopButton.transform, PurseWidth - 12f - 124f, 72f, 124f, 34f);
            shopButton.onClick.AddListener(ToggleShop);

            const float slotW = 92f, slotH = 52f, gap = 6f, top = 118f;
            for (int i = 0; i < HeroInventory.SlotCount; i++)
            {
                int col = i % 3, row = i / 3;
                RectTransform s = Panel($"Slot{i + 1}", purse, SlotColor, true);
                PlaceTop(s, 12f + col * (slotW + gap), top + row * (slotH + gap), slotW, slotH);
                var widget = s.gameObject.AddComponent<SlotWidget>();
                widget.View = this;
                widget.Index = i;
                widget.Background = s.GetComponent<Image>();
                widget.Icon = Icon(s, "Icon", 38f);
                widget.Hotkey = Label(s, "Key", KeyBindings.Short(GameAction.Item1 + i), 11f, muted, bodyFont, TextAlignmentOptions.TopLeft);
                PlaceInset(widget.Hotkey.rectTransform, 5f, 3f);
                widget.Name = Label(s, "Name", "", 14f, cream, titleFont, TextAlignmentOptions.Center);
                PlaceInset(widget.Name.rectTransform, 4f, 4f);
                widget.Charges = Label(s, "Charges", "", 13f, goldLight, bodyFont, TextAlignmentOptions.BottomRight);
                PlaceInset(widget.Charges.rectTransform, 6f, 3f);
                slotWidgets[i] = widget;
            }

            BuildTeleportSlot();
        }

        /// <summary>Слот свитка телепортации: значок, число свитков, перезарядка, прогресс канала, клавиша.</summary>
        private void BuildTeleportSlot()
        {
            const float size = 62f;
            tpSlot = Panel("TeleportSlot", root, SlotColor, true);
            Place(tpSlot, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-Margin - PurseWidth - 10f, Margin + 4f), new Vector2(size, size));
            tpBackground = tpSlot.GetComponent<Image>();
            tpBackground.raycastTarget = true;

            tpIcon = Icon(tpSlot, "Icon", 46f);
            ItemData scroll = settings.FindItem(EconomySettings.TeleportScrollId);
            if (scroll != null && scroll.icon != null)
            {
                tpIcon.sprite = scroll.icon;
                tpIcon.enabled = true;
            }

            // Перезарядка — тёмная «шторка» сверху вниз, как у способностей.
            tpCooldown = Panel("Cooldown", tpSlot, new Color(0f, 0f, 0f, 0.62f), false).GetComponent<Image>();
            PlaceInset((RectTransform)tpCooldown.transform, 0f, 0f);
            tpCooldown.raycastTarget = false;
            tpCooldown.type = Image.Type.Filled;
            tpCooldown.fillMethod = Image.FillMethod.Vertical;
            tpCooldown.fillOrigin = (int)Image.OriginVertical.Top;
            tpCooldown.fillAmount = 0f;
            tpCooldown.sprite = null;
            tpCooldownText = Label(tpSlot, "CooldownText", "", 18f, cream, titleFont, TextAlignmentOptions.Center);
            PlaceInset(tpCooldownText.rectTransform, 0f, 0f);

            // Канал — золотая полоса снизу, заполняется за 3 секунды.
            tpChannel = Panel("Channel", tpSlot, goldLight, false).GetComponent<Image>();
            var channelRt = (RectTransform)tpChannel.transform;
            channelRt.anchorMin = new Vector2(0f, 0f);
            channelRt.anchorMax = new Vector2(0f, 0f);
            channelRt.pivot = new Vector2(0f, 0f);
            channelRt.anchoredPosition = Vector2.zero;
            channelRt.sizeDelta = new Vector2(0f, 4f);
            tpChannel.raycastTarget = false;

            tpKey = Label(tpSlot, "Key", KeyBindings.Short(GameAction.Teleport), 11f, muted, bodyFont, TextAlignmentOptions.TopLeft);
            PlaceInset(tpKey.rectTransform, 5f, 3f);
            tpCharges = Label(tpSlot, "Charges", "", 15f, goldLight, titleFont, TextAlignmentOptions.BottomRight);
            PlaceInset(tpCharges.rectTransform, 5f, 3f);

            var widget = tpSlot.gameObject.AddComponent<TeleportWidget>();
            widget.View = this;
        }

        private void UpdateTeleportSlot()
        {
            if (tpSlot == null)
                return;
            bool has = teleport != null;
            tpSlot.gameObject.SetActive(has);
            if (!has)
                return;

            int charges = teleport.Charges;
            tpCharges.SetText(charges > 0 ? charges.ToString() : "0");
            tpCharges.color = charges > 0 ? goldLight : new Color(1f, 0.5f, 0.42f);
            float cd = teleport.CooldownRemaining;
            tpCooldown.fillAmount = cd > 0f ? cd / Mathf.Max(1f, teleport.Cooldown) : (charges > 0 ? 0f : 1f);
            tpCooldownText.SetText(cd > 0f ? Mathf.CeilToInt(cd).ToString() : string.Empty);
            if (tpIcon.sprite != null)
                tpIcon.color = charges > 0 && cd <= 0f ? Color.white : new Color(0.55f, 0.55f, 0.6f, 1f);

            var channelRt = (RectTransform)tpChannel.transform;
            channelRt.sizeDelta = new Vector2(teleport.IsChanneling ? teleport.ChannelProgress * tpSlot.rect.width : 0f, 4f);
            // Подсветка, пока игрок выбирает, куда телепортироваться.
            bool targeting = PlayerCommander.Instance != null && PlayerCommander.Instance.IsTargetingTeleport;
            tpBackground.color = targeting || teleport.IsChanneling ? new Color(0.24f, 0.22f, 0.14f, 0.98f) : SlotColor;
            if (tooltipSlot == TeleportTooltip) RefreshTooltip();
        }

        private void OnTeleportSlotClicked()
        {
            if (PlayerCommander.Instance != null)
                PlayerCommander.Instance.BeginTeleport();
        }

        // ---------------- Подсказка предмета ----------------

        private void BuildTooltip()
        {
            tooltip = Panel("ItemTooltip", root, PanelColor, true);
            tooltip.anchorMin = tooltip.anchorMax = new Vector2(1f, 0f);
            tooltip.pivot = new Vector2(1f, 0f);
            tooltip.anchoredPosition = new Vector2(-Margin - PurseWidth - 8f, Margin);
            tooltip.sizeDelta = new Vector2(300f, 0f);
            tooltip.GetComponent<Image>().raycastTarget = false;
            var layout = tooltip.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.padding = new RectOffset(14, 14, 10, 12);
            layout.spacing = 4f;
            layout.childControlHeight = true;
            layout.childControlWidth = true;
            layout.childForceExpandHeight = false;
            var fitter = tooltip.gameObject.AddComponent<ContentSizeFitter>();
            fitter.verticalFit = ContentSizeFitter.FitMode.PreferredSize;

            tooltipTitle = Label(tooltip, "Title", "", 19f, goldLight, titleFont, TextAlignmentOptions.Left);
            tooltipBody = Label(tooltip, "Body", "", 14f, cream, bodyFont, TextAlignmentOptions.Left);
            tooltipBody.textWrappingMode = TextWrappingModes.Normal;
            tooltipHint = Label(tooltip, "Hint", "", 12f, muted, bodyFont, TextAlignmentOptions.Left);
            tooltipHint.textWrappingMode = TextWrappingModes.Normal;
        }

        private void ShowSlotTooltip(int index)
        {
            tooltipSlot = index;
            RefreshTooltip();
        }

        private void HideTooltip()
        {
            tooltipSlot = -1;
            tooltip.gameObject.SetActive(false);
        }

        private void RefreshTooltip()
        {
            if (tooltipSlot == TeleportTooltip)
            {
                RefreshTeleportTooltip();
                return;
            }
            if (tooltipSlot < 0 || inventory == null || inventory[tooltipSlot].IsEmpty)
            {
                tooltip.gameObject.SetActive(false);
                return;
            }
            InventorySlot slot = inventory[tooltipSlot];
            tooltipTitle.SetText(slot.Item.displayName);
            tooltipBody.SetText(slot.Item.BuildTooltip());
            string use = slot.Item.IsConsumable ? $"Click or press {tooltipSlot + 1} to use.  " : string.Empty;
            tooltipHint.SetText($"{use}Right-click to sell for {inventory.SellPrice(tooltipSlot)} gold (at the shop).");
            tooltip.gameObject.SetActive(true);
        }

        private void RefreshTeleportTooltip()
        {
            if (teleport == null)
            {
                tooltip.gameObject.SetActive(false);
                return;
            }
            ItemData scroll = settings.FindItem(EconomySettings.TeleportScrollId);
            tooltipTitle.SetText(scroll != null ? scroll.displayName : "Town Portal Scroll");
            string cd = teleport.CooldownRemaining > 0f ? $"  ·  ready in {Mathf.CeilToInt(teleport.CooldownRemaining)} s" : string.Empty;
            tooltipBody.SetText($"Scrolls: {teleport.Charges} / {teleport.MaxCharges}{cd}\n" +
                                $"Channel {teleport.ChannelTime:0.#} s, then appear next to the allied tower closest to the chosen spot. " +
                                $"Cooldown {teleport.Cooldown:0} s. Any order interrupts the channel; the scroll is kept.");
            string key = KeyBindings.Label(GameAction.Teleport);
            tooltipHint.SetText($"Press {key} (or click), then click the map or minimap. Press {key} twice to go to the fountain. " +
                                $"More scrolls: {(scroll != null ? scroll.cost : 90)} gold in the shop.");
            tooltip.gameObject.SetActive(true);
        }

        private void ShowTeleportTooltip()
        {
            tooltipSlot = TeleportTooltip;
            RefreshTooltip();
        }

        // ---------------- Магазин ----------------

        // Раздел магазина: предмет может попасть в несколько (например, броня и здоровье — «Защита»).
        private enum ShopFilter { All, Consumables, Attack, Defense, Magic, Speed }

        private static readonly (ShopFilter filter, string caption)[] ShopTabNames =
        {
            (ShopFilter.All, "ALL"), (ShopFilter.Consumables, "POTIONS"), (ShopFilter.Attack, "ATTACK"),
            (ShopFilter.Defense, "DEFENSE"), (ShopFilter.Magic, "MAGIC"), (ShopFilter.Speed, "SPEED")
        };

        private const float ShopWidth = 780f;
        private const float ShopHeight = 640f;
        private const float GridLeft = 14f, GridTop = 140f, TileW = 106f, TileH = 104f, TileGap = 8f;
        private const int GridColumns = 4;
        private const float DetailLeft = GridLeft + GridColumns * TileW + (GridColumns - 1) * TileGap + 16f;

        private static bool InFilter(ItemData item, ShopFilter filter)
        {
            UnitStatBonus s = item.stats;
            return filter switch
            {
                ShopFilter.Consumables => item.IsConsumable,
                ShopFilter.Attack => s.damage > 0f || s.attackSpeed > 0f || s.damagePercent > 0f,
                ShopFilter.Defense => s.maxHealth > 0f || s.armor > 0f || s.magicResist > 0f || s.healthRegen > 0f,
                ShopFilter.Magic => s.maxMana > 0f || s.manaRegen > 0f,
                ShopFilter.Speed => s.moveSpeedPercent > 0f,
                _ => true
            };
        }

        private static string CategoryTag(ItemData item) => item.category switch
        {
            ItemCategory.Consumable => "CONSUMABLE",
            ItemCategory.Upgrade => "ADVANCED",
            _ => "BASIC"
        };

        /// <summary>
        /// Окно магазина: статус (у лавки или нет), разделы, сетка предметов с иконками и ценой,
        /// справа — карточка выбранного предмета с характеристиками и кнопкой покупки с понятной причиной отказа.
        /// ЛКМ — выбрать, ПКМ или двойной клик — купить сразу.
        /// </summary>
        private void BuildShop()
        {
            List<ItemData> items = settings.shopItems ?? new List<ItemData>();

            shop = Panel("Shop", root, PanelColor, true);
            Place(shop, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-Margin, Margin + PurseHeight + 8f),
                new Vector2(ShopWidth, ShopHeight));

            // Шапка
            TMP_Text title = Label(shop, "Title", "SHOP", 30f, goldLight, titleFont, TextAlignmentOptions.Left);
            PlaceTop(title.rectTransform, 16f, 10f, 200f, 36f);
            TMP_Text goldCaption = Label(shop, "GoldCaption", "GOLD", 12f, muted, bodyFont, TextAlignmentOptions.Right);
            PlaceTop(goldCaption.rectTransform, ShopWidth - 16f - 44f - 190f, 12f, 70f, 16f);
            shopGold = Label(shop, "Gold", "0", 26f, gold, titleFont, TextAlignmentOptions.Right);
            PlaceTop(shopGold.rectTransform, ShopWidth - 16f - 44f - 120f, 8f, 110f, 32f);
            Button close = MakeButton(shop, "Close", "X", out _);
            PlaceTop((RectTransform)close.transform, ShopWidth - 16f - 36f, 10f, 36f, 32f);
            close.onClick.AddListener(() => SetShopOpen(false));

            // Статус: можно ли сейчас покупать
            RectTransform status = Panel("Status", shop, new Color(0.2f, 0.4f, 0.24f, 0.6f), false);
            PlaceTop(status, 14f, 54f, ShopWidth - 28f, 30f);
            shopStatusBack = status.GetComponent<Image>();
            shopStatus = Label(status, "Text", "", 14f, cream, bodyFont, TextAlignmentOptions.Left);
            PlaceInset(shopStatus.rectTransform, 12f, 2f);

            // Разделы
            float tabW = (DetailLeft - GridLeft - 16f - (ShopTabNames.Length - 1) * 6f) / ShopTabNames.Length;
            for (int i = 0; i < ShopTabNames.Length; i++)
            {
                var (filter, caption) = ShopTabNames[i];
                Button tab = MakeButton(shop, "Tab " + caption, caption, out TMP_Text tabLabel);
                tabLabel.fontSize = 13f;
                PlaceTop((RectTransform)tab.transform, GridLeft + i * (tabW + 6f), 94f, tabW, 32f);
                tab.onClick.AddListener(() =>
                {
                    shopFilter = filter;
                    GameAudio.PlayUi(error: false);
                    LayoutShopGrid();
                    dirty = true;
                });
                shopTabs.Add((tab, tabLabel, filter));
            }

            // Плитки предметов
            for (int i = 0; i < items.Count; i++)
            {
                ItemData item = items[i];
                if (item == null) continue;
                RectTransform t = Panel($"Item_{item.id}", shop, SlotColor, true);
                var tile = t.gameObject.AddComponent<ShopTile>();
                tile.View = this;
                tile.Item = item;
                tile.Background = t.GetComponent<Image>();
                tile.Border = t.GetComponent<Outline>();
                tile.Icon = Icon(t, "Icon", 52f, 6f);
                tile.Icon.sprite = item.icon;
                tile.Icon.enabled = item.icon != null;
                tile.Fallback = Label(t, "Short", item.icon == null ? item.shortName : "", 15f, cream, titleFont, TextAlignmentOptions.Center);
                PlaceTop(tile.Fallback.rectTransform, 4f, 26f, TileW - 8f, 24f);
                tile.Name = Label(t, "Name", item.displayName, 11.5f, cream, bodyFont, TextAlignmentOptions.Center);
                PlaceTop(tile.Name.rectTransform, 4f, 62f, TileW - 8f, 18f);
                tile.Cost = Label(t, "Cost", item.cost.ToString(), 15f, gold, titleFont, TextAlignmentOptions.Center);
                PlaceTop(tile.Cost.rectTransform, 4f, 80f, TileW - 8f, 20f);
                tile.Owned = Label(t, "Owned", "", 12f, goldLight, bodyFont, TextAlignmentOptions.TopRight);
                PlaceInset(tile.Owned.rectTransform, 6f, 4f);
                shopTiles.Add(tile);
            }

            BuildShopDetails();

            shopHints = Label(shop, "Hints", ShopHintsText(), 12f, muted, bodyFont, TextAlignmentOptions.Center);
            PlaceTop(shopHints.rectTransform, 14f, ShopHeight - 32f, ShopWidth - 28f, 20f);

            LayoutShopGrid();
        }

        private void BuildShopDetails()
        {
            float w = ShopWidth - DetailLeft - 14f;
            RectTransform d = Panel("Details", shop, new Color(0.08f, 0.095f, 0.14f, 0.95f), true);
            PlaceTop(d, DetailLeft, GridTop, w, ShopHeight - GridTop - 44f);
            float h = ShopHeight - GridTop - 44f;

            RectTransform iconBack = Panel("IconBack", d, SlotColor, true);
            PlaceTop(iconBack, 14f, 14f, 76f, 76f);
            detailIcon = Icon(iconBack, "Icon", 60f);
            detailIconText = Label(iconBack, "Short", "", 15f, cream, titleFont, TextAlignmentOptions.Center);
            PlaceInset(detailIconText.rectTransform, 2f, 2f);

            detailName = Label(d, "Name", "", 20f, goldLight, titleFont, TextAlignmentOptions.TopLeft);
            detailName.textWrappingMode = TextWrappingModes.Normal;
            PlaceTop(detailName.rectTransform, 100f, 14f, w - 112f, 48f);
            detailTag = Label(d, "Tag", "", 11f, muted, bodyFont, TextAlignmentOptions.TopLeft);
            PlaceTop(detailTag.rectTransform, 100f, 62f, w - 112f, 16f);
            detailCost = Label(d, "Cost", "", 18f, gold, titleFont, TextAlignmentOptions.TopLeft);
            PlaceTop(detailCost.rectTransform, 100f, 76f, w - 112f, 22f);

            detailBody = Label(d, "Body", "", 14f, cream, bodyFont, TextAlignmentOptions.TopLeft);
            detailBody.textWrappingMode = TextWrappingModes.Normal;
            detailBody.lineSpacing = 6f;
            PlaceTop(detailBody.rectTransform, 14f, 108f, w - 28f, h - 108f - 100f);

            detailReason = Label(d, "Reason", "", 13f, new Color(1f, 0.62f, 0.5f), bodyFont, TextAlignmentOptions.Center);
            detailReason.textWrappingMode = TextWrappingModes.Normal;
            PlaceTop(detailReason.rectTransform, 14f, h - 96f, w - 28f, 34f);

            buyButton = MakeButton(d, "Buy", "BUY", out buyLabel);
            buyLabel.fontSize = 19f;
            PlaceTop((RectTransform)buyButton.transform, 14f, h - 58f, w - 28f, 46f);
            buyButton.onClick.AddListener(() =>
            {
                if (selectedItem != null) Buy(selectedItem);
            });
        }

        /// <summary>Расставить плитки текущего раздела по сетке; остальные скрыть.</summary>
        private void LayoutShopGrid()
        {
            int index = 0;
            foreach (ShopTile tile in shopTiles)
            {
                bool show = InFilter(tile.Item, shopFilter);
                tile.gameObject.SetActive(show);
                if (!show) continue;
                int col = index % GridColumns, row = index / GridColumns;
                PlaceTop((RectTransform)tile.transform, GridLeft + col * (TileW + TileGap), GridTop + row * (TileH + TileGap), TileW, TileH);
                index++;
            }
            if (selectedItem == null || !InFilter(selectedItem, shopFilter))
                selectedItem = shopTiles.Find(t => t.gameObject.activeSelf)?.Item;
        }

        public bool ShopOpen => shop != null && shop.gameObject.activeSelf;

        private void ToggleShop() => SetShopOpen(!ShopOpen);

        private void SetShopOpen(bool open)
        {
            if (shop == null || ShopOpen == open) return;
            shop.gameObject.SetActive(open);
            hoveredItem = null;
            GameAudio.PlayUi(error: false);
            dirty = true;
        }

        private bool CloseShopOnEscape()
        {
            if (!ShopOpen) return false;
            SetShopOpen(false);
            return true;
        }

        private void Buy(ItemData item)
        {
            if (inventory == null || item == null) return;
            // Проверяем сразу, чтобы мгновенно показать ошибку; покупку исполнит PlayerCommands (в сети — сервер).
            string error = inventory.BuyError(item);
            if (error != null)
            {
                HeroInventory.Notify(inventory, error);
                return;
            }
            PlayerCommands.BuyItem(item.id);
            GameAudio.PlayUi(error: false);
        }

        private void SelectItem(ItemData item)
        {
            // Двойной клик по той же плитке — покупка.
            if (item == lastClickItem && Time.unscaledTime - lastClickTime < 0.35f)
            {
                Buy(item);
                lastClickItem = null;
            }
            else
            {
                lastClickItem = item;
                lastClickTime = Time.unscaledTime;
                GameAudio.PlayUi(error: false);
            }
            selectedItem = item;
            dirty = true;
        }

        private void HoverItem(ItemData item)
        {
            hoveredItem = item;
            dirty = true;
        }

        /// <summary>Причина, по которой предмет нельзя купить, понятным языком (null — можно).</summary>
        private string BuyBlocker(ItemData item, out string buttonText)
        {
            if (inventory == null || progression == null)
            {
                buttonText = "BUY";
                return "No hero";
            }
            if (progression.Gold < item.cost)
            {
                buttonText = $"NEED {item.cost - progression.Gold} MORE GOLD";
                return "Earn gold by last-hitting creeps and destroying towers.";
            }
            if (!inventory.InShopRange)
            {
                buttonText = "GO TO THE SHOP";
                return "Return to your base shop or fountain to buy.";
            }
            if (!inventory.HasFreeSlot(item))
            {
                buttonText = "INVENTORY FULL";
                return "Sell an item (right-click its slot) to make room.";
            }
            buttonText = $"BUY  ·  {item.cost}";
            return null;
        }

        // ---------------- Ввод и обновление ----------------

        private void OnDestroy() => Bind(null);

        private void OnEnable()
        {
            HeroInventory.Message += OnInventoryMessage;
            UiEscape.Register(CloseShopOnEscape);
            GameSettings.Changed += RefreshHotkeys;
            RefreshHotkeys();
        }

        private void OnDisable()
        {
            HeroInventory.Message -= OnInventoryMessage;
            UiEscape.Unregister(CloseShopOnEscape);
            GameSettings.Changed -= RefreshHotkeys;
        }

        private static string ShopHintsText() =>
            $"<color=#E9C582>{KeyBindings.Label(GameAction.Shop)}</color> open / close   ·   <color=#E9C582>Right-click</color> or double-click an item to buy   ·   " +
            "<color=#E9C582>Right-click</color> an inventory slot to sell";

        /// <summary>Подписи клавиш магазина и предметов — после переназначения в настройках.</summary>
        private void RefreshHotkeys()
        {
            if (shopButtonLabel != null)
                shopButtonLabel.SetText($"SHOP   {KeyBindings.Short(GameAction.Shop)}");
            if (shopHints != null)
                shopHints.SetText(ShopHintsText());
            for (int i = 0; i < slotWidgets.Length; i++)
                if (slotWidgets[i] != null && slotWidgets[i].Hotkey != null)
                    slotWidgets[i].Hotkey.SetText(KeyBindings.Short(GameAction.Item1 + i));
            if (tpKey != null)
                tpKey.SetText(KeyBindings.Short(GameAction.Teleport));
        }

        private void OnInventoryMessage(HeroInventory source, string message)
        {
            if (source != inventory) return;
            if (PlayerCommander.Instance != null) PlayerCommander.Instance.ShowMessage(message);
            GameAudio.PlayUi(error: true);
        }

        private void Bind(Unit unit)
        {
            if (progression != null)
            {
                progression.Changed -= OnProgressChanged;
                progression.GoldGained -= OnGoldGained;
                progression.LeveledUp -= OnLeveledUp;
            }
            if (inventory != null) inventory.Changed -= OnInventoryChanged;

            hero = unit;
            progression = unit != null ? unit.GetComponent<HeroProgression>() : null;
            inventory = unit != null ? unit.GetComponent<HeroInventory>() : null;
            teleport = unit != null ? unit.GetComponent<HeroTeleport>() : null;

            if (progression != null)
            {
                progression.Changed += OnProgressChanged;
                progression.GoldGained += OnGoldGained;
                progression.LeveledUp += OnLeveledUp;
            }
            if (inventory != null) inventory.Changed += OnInventoryChanged;
            dirty = true;
        }

        private void OnProgressChanged(HeroProgression p) => dirty = true;
        private void OnInventoryChanged(HeroInventory inv) => dirty = true;

        private void OnGoldGained(HeroProgression p, int amount, Vector3? source)
        {
            // Пассивное золото не показываем — только добивания и награды за постройки.
            if (source.HasValue)
                ShowPopup(source.Value + Vector3.up * 2.2f, $"+{amount}", gold, 22f);
        }

        private void OnLeveledUp(HeroProgression p, int level)
        {
            if (hero != null)
                ShowPopup(hero.Position + Vector3.up * (hero.BarHeight + 1f), $"LEVEL {level}", goldLight, 30f);
            GameAudio.PlayUi(error: false);
        }

        private void Update()
        {
            MatchManager match = MatchManager.Instance;
            Unit player = match != null ? match.LocalHero : null;
            if (player != hero)
                Bind(player);

            bool visible = progression != null && (match == null || match.Phase != MatchPhase.Ended);
            group.alpha = Mathf.MoveTowards(group.alpha, visible ? 1f : 0f, Time.unscaledDeltaTime * 3f);
            group.blocksRaycasts = visible;
            if (!visible)
            {
                if (ShopOpen) shop.gameObject.SetActive(false);
                UpdatePopups();
                return;
            }

            HandleKeys(match);
            UpdateTeleportSlot();

            if (Time.unscaledTime >= nextRangeCheck)
            {
                nextRangeCheck = Time.unscaledTime + 0.25f;
                bool inRange = inventory != null && inventory.InShopRange;
                if (inRange != lastInRange)
                {
                    lastInRange = inRange;
                    dirty = true;
                }
            }

            if (dirty)
            {
                dirty = false;
                Refresh();
            }

            // Пульс надписи об очках умений.
            if (progression.SkillPoints > 0)
            {
                Color c = gold;
                c.a = 0.55f + 0.45f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 3f));
                skillText.color = c;
            }

            UpdatePopups();
        }

        private void HandleKeys(MatchManager match)
        {
            Keyboard kb = Keyboard.current;
            if (kb == null || GamePause.IsPaused)
                return;
            // Ctrl + цифра не используем, чтобы не мешать будущим горячим клавишам.
            if (kb.ctrlKey.isPressed)
                return;

            if (KeyBindings.Pressed(GameAction.Shop))
                ToggleShop();

            if (inventory == null)
                return;
            for (int i = 0; i < HeroInventory.SlotCount; i++)
                if (KeyBindings.Pressed(GameAction.Item1 + i)) UseSlot(i);
        }

        private void UseSlot(int index)
        {
            if (inventory == null || inventory[index].IsEmpty) return;
            string error = inventory.UseError(index);
            if (error != null)
            {
                HeroInventory.Notify(inventory, error);
                return;
            }
            PlayerCommands.UseItem(index);
            GameAudio.PlayUi(error: false);
        }

        private void SellSlot(int index)
        {
            if (inventory == null || inventory[index].IsEmpty) return;
            string error = inventory.SellError(index);
            if (error != null)
            {
                HeroInventory.Notify(inventory, error);
                return;
            }
            PlayerCommands.SellItem(index);
            GameAudio.PlayUi(error: false);
        }

        private static string AbilityKeys() =>
            $"{HeroAbilities.Hotkey(0)}/{HeroAbilities.Hotkey(1)}/{HeroAbilities.Hotkey(2)}/{HeroAbilities.Hotkey(3)}";

        private void Refresh()
        {
            if (progression == null)
                return;

            levelText.SetText("LEVEL {0:0}", progression.Level);
            skillText.SetText(progression.SkillPoints > 0
                ? $"+{progression.SkillPoints} SKILL POINT{(progression.SkillPoints > 1 ? "S" : "")}  ·  CTRL+{AbilityKeys()}"
                : string.Empty);
            if (progression.SkillPoints == 0) skillText.color = gold;

            xpFill.anchorMax = new Vector2(progression.LevelProgress, 1f);
            if (progression.IsMaxLevel) xpText.SetText("MAX LEVEL");
            else xpText.SetText("{0:0} / {1:0} XP", progression.XpIntoLevel, progression.XpLevelSpan);
            goldText.SetText("{0:0}", progression.Gold);

            for (int i = 0; i < slotWidgets.Length; i++)
            {
                InventorySlot slot = inventory != null ? inventory[i] : null;
                SlotWidget w = slotWidgets[i];
                bool empty = slot == null || slot.IsEmpty;
                bool hasIcon = !empty && slot.Item.icon != null;
                w.Icon.sprite = hasIcon ? slot.Item.icon : null;
                w.Icon.enabled = hasIcon;
                w.Name.SetText(empty || hasIcon ? string.Empty : slot.Item.shortName);
                w.Charges.SetText(!empty && slot.Item.IsConsumable && slot.Charges > 1 ? slot.Charges.ToString() : string.Empty);
                w.Background.color = empty ? SlotColor : new Color(0.15f, 0.16f, 0.22f, 0.98f);
            }
            if (tooltipSlot >= 0) RefreshTooltip();

            if (ShopOpen)
                RefreshShop();
        }

        private static readonly Color CantAfford = new Color(0.9f, 0.42f, 0.36f);

        private void RefreshShop()
        {
            bool inRange = inventory != null && inventory.InShopRange;
            shopGold.SetText("{0:0}", progression.Gold);
            shopStatus.SetText(inRange
                ? "AT THE SHOP  ·  select an item, then buy it"
                : "AWAY FROM THE SHOP  ·  you can browse, but buying works only at your base shop or fountain");
            shopStatusBack.color = inRange ? new Color(0.2f, 0.42f, 0.25f, 0.6f) : new Color(0.5f, 0.24f, 0.18f, 0.6f);

            foreach (var (button, label, filter) in shopTabs)
            {
                bool active = filter == shopFilter;
                label.color = active ? goldLight : muted;
                button.GetComponent<Image>().color = active ? new Color(0.3f, 0.25f, 0.14f, 0.98f) : new Color(0.16f, 0.14f, 0.1f, 0.95f);
            }

            foreach (ShopTile tile in shopTiles)
            {
                ItemData item = tile.Item;
                bool affordable = progression.Gold >= item.cost;
                bool selected = item == selectedItem;
                int owned = OwnedCount(item);
                tile.Icon.color = affordable ? Color.white : new Color(1f, 1f, 1f, 0.35f);
                tile.Fallback.color = affordable ? cream : cream * Dim;
                tile.Name.color = affordable ? cream : cream * Dim;
                tile.Cost.color = affordable ? gold : CantAfford;
                tile.Owned.SetText(owned > 0 ? $"x{owned}" : string.Empty);
                tile.Background.color = selected ? new Color(0.24f, 0.22f, 0.16f, 0.98f)
                    : item == hoveredItem ? RowHover : SlotColor;
                Color border = selected ? goldLight : goldDim;
                border.a = selected ? 1f : 0.75f;
                tile.Border.effectColor = border;
                tile.Border.effectDistance = selected ? new Vector2(2f, -2f) : new Vector2(1f, -1f);
            }

            // Карточка: предмет под курсором, иначе выбранный.
            ItemData shown = hoveredItem ?? selectedItem;
            if (shown == null)
                return;
            detailIcon.sprite = shown.icon;
            detailIcon.enabled = shown.icon != null;
            detailIconText.SetText(shown.icon == null ? shown.shortName : string.Empty);
            detailName.SetText(shown.displayName);
            detailTag.SetText(CategoryTag(shown));
            detailCost.SetText($"{shown.cost} GOLD");
            detailCost.color = progression.Gold >= shown.cost ? gold : CantAfford;
            detailBody.SetText(DescribeItem(shown));

            ItemData target = selectedItem ?? shown;
            string reason = BuyBlocker(target, out string buttonText);
            buyLabel.SetText(target == shown ? buttonText : $"{buttonText}  ({target.shortName})");
            buyButton.interactable = reason == null;
            detailReason.SetText(reason ?? string.Empty);
        }

        /// <summary>Сколько таких предметов у героя (расходники — по зарядам).</summary>
        private int OwnedCount(ItemData item)
        {
            if (inventory == null) return 0;
            int count = 0;
            for (int i = 0; i < HeroInventory.SlotCount; i++)
            {
                InventorySlot slot = inventory[i];
                if (slot != null && !slot.IsEmpty && slot.Item.id == item.id)
                    count += item.IsConsumable ? Mathf.Max(1, slot.Charges) : 1;
            }
            return count;
        }

        /// <summary>Описание для карточки: каждая прибавка с новой строки, эффект использования, описание.</summary>
        private string DescribeItem(ItemData item)
        {
            var sb = new StringBuilder();
            var stats = new StringBuilder();
            item.stats.Describe(stats);
            foreach (string line in stats.ToString().Split('\n'))
                if (!string.IsNullOrWhiteSpace(line))
                    sb.Append("<color=#9FE39A>").Append(line.Trim()).Append("</color>\n");
            if (item.restoreHealth > 0f || item.restoreMana > 0f)
            {
                sb.Append("<color=#E9C582>Use:</color> restores ");
                if (item.restoreHealth > 0f) sb.Append($"{item.restoreHealth:0} health");
                if (item.restoreHealth > 0f && item.restoreMana > 0f) sb.Append(" and ");
                if (item.restoreMana > 0f) sb.Append($"{item.restoreMana:0} mana");
                if (item.restoreDuration > 0f) sb.Append($" over {item.restoreDuration:0.#} s");
                sb.Append('\n');
                if (item.chargesPerPurchase > 1) sb.Append($"{item.chargesPerPurchase} charges per purchase\n");
            }
            if (!string.IsNullOrEmpty(item.description))
                sb.Append("\n<i><color=#A8B5C7>").Append(item.description).Append("</color></i>");
            return sb.ToString();
        }

        // ---------------- Всплывающие надписи ----------------

        private sealed class Popup
        {
            public TMP_Text Text;
            public Vector3 World;
            public float Age;
            public float Life;
        }

        private void ShowPopup(Vector3 world, string text, Color color, float size)
        {
            Popup p = null;
            for (int i = 0; i < popups.Count; i++)
                if (!popups[i].Text.gameObject.activeSelf) { p = popups[i]; break; }
            if (p == null)
            {
                TMP_Text t = Label(root, "Popup", "", size, color, titleFont, TextAlignmentOptions.Center);
                t.rectTransform.anchorMin = t.rectTransform.anchorMax = Vector2.zero;
                t.rectTransform.sizeDelta = new Vector2(240f, 40f);
                p = new Popup { Text = t };
                popups.Add(p);
            }
            p.Text.SetText(text);
            p.Text.color = color;
            p.Text.fontSize = size;
            p.World = world;
            p.Age = 0f;
            p.Life = 1.1f;
            p.Text.gameObject.SetActive(true);
            PositionPopup(p);
        }

        private void UpdatePopups()
        {
            for (int i = 0; i < popups.Count; i++)
            {
                Popup p = popups[i];
                if (!p.Text.gameObject.activeSelf) continue;
                p.Age += Time.unscaledDeltaTime;
                if (p.Age >= p.Life)
                {
                    p.Text.gameObject.SetActive(false);
                    continue;
                }
                PositionPopup(p);
                Color c = p.Text.color;
                c.a = 1f - Mathf.Clamp01((p.Age - p.Life * 0.6f) / (p.Life * 0.4f));
                p.Text.color = c;
            }
        }

        private void PositionPopup(Popup p)
        {
            Camera cam = Camera.main;
            if (cam == null) return;
            Vector3 screen = cam.WorldToScreenPoint(p.World);
            if (screen.z < 0f)
            {
                p.Text.gameObject.SetActive(false);
                return;
            }
            Camera uiCamera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(root, screen, uiCamera, out Vector2 local))
            {
                Vector2 origin = new Vector2(root.rect.width * root.pivot.x, root.rect.height * root.pivot.y);
                p.Text.rectTransform.anchoredPosition = local + origin + Vector2.up * (p.Age * 50f);
            }
        }

        // ---------------- Виджеты ----------------

        /// <summary>Слот свитка: клик — выбрать точку телепорта, наведение — подсказка.</summary>
        private sealed class TeleportWidget : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
        {
            public EconomyHudView View;

            public void OnPointerClick(PointerEventData e)
            {
                if (e.button == PointerEventData.InputButton.Left) View.OnTeleportSlotClicked();
            }

            public void OnPointerEnter(PointerEventData e) => View.ShowTeleportTooltip();
            public void OnPointerExit(PointerEventData e) => View.HideTooltip();
        }

        private sealed class SlotWidget : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
        {
            public EconomyHudView View;
            public int Index;
            public Image Background;
            public Image Icon;
            public TMP_Text Hotkey;
            public TMP_Text Name;
            public TMP_Text Charges;

            public void OnPointerClick(PointerEventData e)
            {
                if (e.button == PointerEventData.InputButton.Left) View.UseSlot(Index);
                else if (e.button == PointerEventData.InputButton.Right) View.SellSlot(Index);
            }

            public void OnPointerEnter(PointerEventData e) => View.ShowSlotTooltip(Index);
            public void OnPointerExit(PointerEventData e) => View.HideTooltip();
        }

        /// <summary>Плитка предмета: ЛКМ — выбрать (двойной клик — купить), ПКМ — купить сразу, наведение — карточка.</summary>
        private sealed class ShopTile : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
        {
            public EconomyHudView View;
            public ItemData Item;
            public Image Background;
            public Outline Border;
            public Image Icon;
            public TMP_Text Fallback;
            public TMP_Text Name;
            public TMP_Text Cost;
            public TMP_Text Owned;

            public void OnPointerClick(PointerEventData e)
            {
                if (e.button == PointerEventData.InputButton.Left) View.SelectItem(Item);
                else if (e.button == PointerEventData.InputButton.Right) View.Buy(Item);
            }

            public void OnPointerEnter(PointerEventData e) => View.HoverItem(Item);

            public void OnPointerExit(PointerEventData e)
            {
                if (View.hoveredItem == Item) View.HoverItem(null);
            }
        }

        // ---------------- Построение UI ----------------

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }

        private static void Place(RectTransform rt, Vector2 anchor, Vector2 pivot, Vector2 position, Vector2 size)
        {
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = pivot;
            rt.anchoredPosition = position;
            rt.sizeDelta = size;
        }

        /// <summary>Позиция от левого верхнего угла родителя (как в макете).</summary>
        private static void PlaceTop(RectTransform rt, float x, float y, float width, float height)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(width, height);
        }

        private static void PlaceInset(RectTransform rt, float x, float y)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(x, y);
            rt.offsetMax = new Vector2(-x, -y);
        }

        private RectTransform Panel(string name, Transform parent, Color color, bool outline)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.color = color;
            if (outline)
            {
                var o = go.AddComponent<Outline>();
                Color c = goldDim;
                c.a = 0.75f;
                o.effectColor = c;
                o.effectDistance = new Vector2(1f, -1f);
            }
            return rt;
        }

        /// <summary>Иконка по центру родителя (top — отступ сверху; без него — по центру).</summary>
        private static Image Icon(Transform parent, string name, float size, float top = -1f)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            if (top >= 0f)
            {
                rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
                rt.pivot = new Vector2(0.5f, 1f);
                rt.anchoredPosition = new Vector2(0f, -top);
            }
            else
            {
                rt.anchorMin = rt.anchorMax = rt.pivot = new Vector2(0.5f, 0.5f);
                rt.anchoredPosition = Vector2.zero;
            }
            rt.sizeDelta = new Vector2(size, size);
            var image = go.GetComponent<Image>();
            image.preserveAspect = true;
            image.raycastTarget = false;
            image.enabled = false;
            return image;
        }

        private TMP_Text Label(Transform parent, string name, string text, float size, Color color, TMP_FontAsset font,
            TextAlignmentOptions alignment)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<TextMeshProUGUI>();
            if (font != null) t.font = font;
            t.fontSize = size;
            t.color = color;
            t.alignment = alignment;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Overflow;
            t.raycastTarget = false;
            t.SetText(text);
            return t;
        }

        private Button MakeButton(Transform parent, string name, string caption, out TMP_Text label)
        {
            RectTransform rt = Panel(name, parent, new Color(0.16f, 0.14f, 0.1f, 0.95f), true);
            var button = rt.gameObject.AddComponent<Button>();
            ColorBlock colors = button.colors;
            colors.highlightedColor = new Color(1.25f, 1.2f, 1.1f, 1f);
            colors.pressedColor = new Color(0.8f, 0.75f, 0.65f, 1f);
            button.colors = colors;
            label = Label(rt, "Label", caption, 15f, goldLight, titleFont, TextAlignmentOptions.Center);
            PlaceInset(label.rectTransform, 2f, 2f);
            return button;
        }
    }
}
