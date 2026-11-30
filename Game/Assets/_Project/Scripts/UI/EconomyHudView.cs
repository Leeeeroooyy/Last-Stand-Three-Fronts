using System.Collections.Generic;
using System.Text;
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
        private static readonly Color RowColor = new Color(0.1f, 0.12f, 0.18f, 0.9f);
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

        // Подсказка
        private RectTransform tooltip;
        private TMP_Text tooltipTitle;
        private TMP_Text tooltipBody;
        private TMP_Text tooltipHint;
        private int tooltipSlot = -1;

        // Магазин
        private RectTransform shop;
        private TMP_Text shopStatus;
        private TMP_Text shopGold;
        private readonly List<ShopRow> shopRows = new List<ShopRow>();

        // Всплывающие надписи
        private readonly List<Popup> popups = new List<Popup>();

        private Unit hero;
        private HeroProgression progression;
        private HeroInventory inventory;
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

            Button shopButton = MakeButton(purse, "ShopButton", "SHOP   B", out _);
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
                widget.Hotkey = Label(s, "Key", (i + 1).ToString(), 11f, muted, bodyFont, TextAlignmentOptions.TopLeft);
                PlaceInset(widget.Hotkey.rectTransform, 5f, 3f);
                widget.Name = Label(s, "Name", "", 14f, cream, titleFont, TextAlignmentOptions.Center);
                PlaceInset(widget.Name.rectTransform, 4f, 4f);
                widget.Charges = Label(s, "Charges", "", 13f, goldLight, bodyFont, TextAlignmentOptions.BottomRight);
                PlaceInset(widget.Charges.rectTransform, 6f, 3f);
                slotWidgets[i] = widget;
            }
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

        // ---------------- Магазин ----------------

        private void BuildShop()
        {
            List<ItemData> items = settings.shopItems ?? new List<ItemData>();
            const float rowH = 38f, header = 86f, width = 440f;
            float height = header + items.Count * (rowH + 4f) + 14f;

            shop = Panel("Shop", root, PanelColor, true);
            Place(shop, new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(-Margin, Margin + PurseHeight + 8f), new Vector2(width, height));

            TMP_Text title = Label(shop, "Title", "SHOP", 28f, gold, titleFont, TextAlignmentOptions.Left);
            PlaceTop(title.rectTransform, 16f, 10f, 200f, 34f);
            shopGold = Label(shop, "Gold", "", 18f, gold, titleFont, TextAlignmentOptions.Right);
            PlaceTop(shopGold.rectTransform, width - 16f - 46f - 140f, 16f, 140f, 26f);

            Button close = MakeButton(shop, "Close", "X", out _);
            PlaceTop((RectTransform)close.transform, width - 16f - 36f, 12f, 36f, 32f);
            close.onClick.AddListener(() => SetShopOpen(false));

            shopStatus = Label(shop, "Status", "", 13f, muted, bodyFont, TextAlignmentOptions.Left);
            PlaceTop(shopStatus.rectTransform, 16f, 52f, width - 32f, 22f);

            for (int i = 0; i < items.Count; i++)
            {
                ItemData item = items[i];
                if (item == null) continue;
                RectTransform r = Panel($"Item_{item.id}", shop, RowColor, false);
                PlaceTop(r, 12f, header + i * (rowH + 4f), width - 24f, rowH);

                var row = r.gameObject.AddComponent<ShopRow>();
                row.View = this;
                row.Item = item;
                row.Background = r.GetComponent<Image>();
                row.Name = Label(r, "Name", item.displayName, 15f, cream, titleFont, TextAlignmentOptions.TopLeft);
                PlaceTop(row.Name.rectTransform, 10f, 3f, 300f, 20f);
                row.Stats = Label(r, "Stats", ShortStats(item), 11.5f, muted, bodyFont, TextAlignmentOptions.TopLeft);
                PlaceTop(row.Stats.rectTransform, 10f, 20f, 320f, 16f);
                row.Cost = Label(r, "Cost", item.cost.ToString(), 17f, gold, titleFont, TextAlignmentOptions.Right);
                PlaceTop(row.Cost.rectTransform, width - 24f - 10f - 80f, 8f, 80f, 22f);
                shopRows.Add(row);
            }
        }

        private static string ShortStats(ItemData item)
        {
            var sb = new StringBuilder();
            item.stats.Describe(sb);
            if (item.restoreHealth > 0f || item.restoreMana > 0f)
            {
                if (sb.Length > 0) sb.Append('\n');
                if (item.restoreHealth > 0f) sb.Append($"Restores {item.restoreHealth:0} HP");
                if (item.restoreHealth > 0f && item.restoreMana > 0f) sb.Append(", ");
                else if (item.restoreMana > 0f) sb.Append("Restores ");
                if (item.restoreMana > 0f) sb.Append($"{item.restoreMana:0} mana");
                if (item.restoreDuration > 0f) sb.Append($" over {item.restoreDuration:0} s");
            }
            return sb.Replace('\n', ',').Replace(",", ",  ").ToString();
        }

        public bool ShopOpen => shop != null && shop.gameObject.activeSelf;

        private void ToggleShop() => SetShopOpen(!ShopOpen);

        private void SetShopOpen(bool open)
        {
            if (shop == null || ShopOpen == open) return;
            shop.gameObject.SetActive(open);
            GameAudio.PlayUi(error: false);
            dirty = true;
        }

        private void Buy(ItemData item)
        {
            if (inventory == null) return;
            if (inventory.TryBuy(item))
                GameAudio.PlayUi(error: false);
        }

        // ---------------- Ввод и обновление ----------------

        private void OnDestroy() => Bind(null);

        private void OnEnable() => HeroInventory.Message += OnInventoryMessage;
        private void OnDisable() => HeroInventory.Message -= OnInventoryMessage;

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
            Unit player = match != null ? match.PlayerHero : null;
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

            if (kb.bKey.wasPressedThisFrame)
                ToggleShop();

            if (inventory == null)
                return;
            if (kb.digit1Key.wasPressedThisFrame) UseSlot(0);
            if (kb.digit2Key.wasPressedThisFrame) UseSlot(1);
            if (kb.digit3Key.wasPressedThisFrame) UseSlot(2);
            if (kb.digit4Key.wasPressedThisFrame) UseSlot(3);
            if (kb.digit5Key.wasPressedThisFrame) UseSlot(4);
            if (kb.digit6Key.wasPressedThisFrame) UseSlot(5);
        }

        private void UseSlot(int index)
        {
            if (inventory != null && !inventory[index].IsEmpty && inventory.TryUse(index))
                GameAudio.PlayUi(error: false);
        }

        private void SellSlot(int index)
        {
            if (inventory != null && !inventory[index].IsEmpty && inventory.TrySell(index))
                GameAudio.PlayUi(error: false);
        }

        private void Refresh()
        {
            if (progression == null)
                return;

            levelText.SetText("LEVEL {0:0}", progression.Level);
            skillText.SetText(progression.SkillPoints > 0
                ? $"+{progression.SkillPoints} SKILL POINT{(progression.SkillPoints > 1 ? "S" : "")}  ·  CTRL+Q/W/E/R"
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
                w.Name.SetText(empty ? string.Empty : slot.Item.shortName);
                w.Charges.SetText(!empty && slot.Item.IsConsumable && slot.Charges > 1 ? slot.Charges.ToString() : string.Empty);
                w.Background.color = empty ? SlotColor : new Color(0.15f, 0.16f, 0.22f, 0.98f);
            }
            if (tooltipSlot >= 0) RefreshTooltip();

            if (ShopOpen)
            {
                bool inRange = inventory != null && inventory.InShopRange;
                shopGold.SetText("{0:0} GOLD", progression.Gold);
                shopStatus.SetText(inRange ? "Click an item to buy it." : "Go to your shop or fountain to buy.");
                shopStatus.color = inRange ? muted : new Color(1f, 0.62f, 0.5f);
                for (int i = 0; i < shopRows.Count; i++)
                {
                    ShopRow row = shopRows[i];
                    bool affordable = progression.Gold >= row.Item.cost;
                    bool canBuy = inRange && affordable && inventory.HasFreeSlot(row.Item);
                    row.Name.color = canBuy ? cream : cream * Dim;
                    row.Cost.color = affordable ? gold : new Color(0.85f, 0.4f, 0.35f);
                }
            }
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

        private sealed class SlotWidget : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
        {
            public EconomyHudView View;
            public int Index;
            public Image Background;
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

        private sealed class ShopRow : MonoBehaviour, IPointerClickHandler, IPointerEnterHandler, IPointerExitHandler
        {
            public EconomyHudView View;
            public ItemData Item;
            public Image Background;
            public TMP_Text Name;
            public TMP_Text Stats;
            public TMP_Text Cost;

            public void OnPointerClick(PointerEventData e)
            {
                if (e.button == PointerEventData.InputButton.Left) View.Buy(Item);
            }

            public void OnPointerEnter(PointerEventData e) => Background.color = RowHover;
            public void OnPointerExit(PointerEventData e) => Background.color = RowColor;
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
