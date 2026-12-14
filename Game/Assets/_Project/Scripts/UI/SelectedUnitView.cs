using LastStand.Controls;
using LastStand.Core;
using LastStand.Heroes;
using LastStand.Map;
using LastStand.Match;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace LastStand.UI
{
    /// <summary>
    /// Панель выбранного юнита (как в Dota 2): ЛКМ по крипу, герою или постройке показывает его имя, сторону,
    /// здоровье, ману и боевые характеристики. Выбор хранит <see cref="PlayerCommander.SelectedUnit"/>;
    /// панель только читает юнит, поэтому одинаково работает на хосте и у клиента (там — по снимкам сервера).
    /// Создаётся кодом поверх HUD, над кошельком.
    /// </summary>
    public sealed class SelectedUnitView : MonoBehaviour
    {
        private const float Width = 312f;
        private const float Height = 178f;
        private const float Margin = 18f;
        /// <summary>Высота кошелька (EconomyHudView) с отступом: панель стоит над ним.</summary>
        private const float BottomOffset = 18f + 236f + 10f;

        private static readonly Color PanelColor = new Color(0.055f, 0.07f, 0.11f, 0.9f);
        private static readonly Color BarBack = new Color(0.03f, 0.04f, 0.07f, 1f);

        private TMP_FontAsset titleFont, bodyFont;
        private Color goldLight, goldDim, cream, muted, allyColor, enemyColor, neutralColor, manaColor;
        private Color dawnColor, duskColor;

        private CanvasGroup group;
        private TMP_Text nameText;
        private TMP_Text kindText;
        private Image healthFill;
        private RectTransform healthFillRect;
        private TMP_Text healthText;
        private TMP_Text healthRegenText;
        private RectTransform manaBar;
        private RectTransform manaFillRect;
        private TMP_Text manaText;
        private TMP_Text damageValue, armorValue, attackValue, rangeValue, speedValue, resistValue;

        private Unit shown;

        /// <summary>Создать панель на Canvas HUD (вызывает бутстрап матча). Повторный вызов вернёт ту же.</summary>
        public static SelectedUnitView Attach()
        {
            var hud = FindAnyObjectByType<HeroHudView>();
            Canvas canvas = hud != null ? hud.GetComponentInParent<Canvas>() : FindAnyObjectByType<Canvas>();
            if (canvas == null)
            {
                Debug.LogWarning("[UI] Нет Canvas HUD — панель выбранного юнита не создана.");
                return null;
            }
            canvas = canvas.rootCanvas;
            var existing = canvas.GetComponentInChildren<SelectedUnitView>(true);
            if (existing != null)
                return existing;

            var go = new GameObject("Selected Unit", typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(canvas.transform, false);
            rt.anchorMin = rt.anchorMax = new Vector2(1f, 0f);
            rt.pivot = new Vector2(1f, 0f);
            rt.anchoredPosition = new Vector2(-Margin, BottomOffset);
            rt.sizeDelta = new Vector2(Width, Height);
            var view = go.AddComponent<SelectedUnitView>();
            view.Build(hud != null ? hud.Theme : null);
            return view;
        }

        private void Build(UiTheme theme)
        {
            titleFont = theme != null ? theme.titleFont : null;
            bodyFont = theme != null ? theme.bodyFont : titleFont;
            goldLight = theme != null ? theme.goldLight : new Color(0.988f, 0.898f, 0.69f);
            goldDim = theme != null ? theme.goldDim : new Color(0.66f, 0.5f, 0.27f);
            cream = theme != null ? theme.cream : new Color(0.933f, 0.878f, 0.761f);
            muted = theme != null ? theme.textMuted : new Color(0.66f, 0.71f, 0.78f);
            allyColor = theme != null ? theme.allyHealth : new Color(0.33f, 0.76f, 0.44f);
            enemyColor = theme != null ? theme.enemyHealth : new Color(0.88f, 0.29f, 0.3f);
            neutralColor = theme != null ? theme.minimapNeutral : new Color(0.86f, 0.78f, 0.52f);
            manaColor = theme != null ? theme.mana : new Color(0.33f, 0.56f, 0.98f);
            dawnColor = theme != null ? theme.dawn : new Color(1f, 0.76f, 0.38f);
            duskColor = theme != null ? theme.dusk : new Color(0.74f, 0.45f, 1f);

            group = gameObject.AddComponent<CanvasGroup>();
            group.alpha = 0f;
            group.blocksRaycasts = false;
            group.interactable = false;

            var background = gameObject.AddComponent<Image>();
            background.color = PanelColor;
            background.raycastTarget = false;
            var outline = gameObject.AddComponent<Outline>();
            Color o = goldDim;
            o.a = 0.75f;
            outline.effectColor = o;
            outline.effectDistance = new Vector2(1f, -1f);

            Transform root = transform;
            const float inner = Width - 24f;

            nameText = Label(root, "Name", "", 20f, goldLight, titleFont, TextAlignmentOptions.Left);
            PlaceTop(nameText.rectTransform, 12f, 8f, inner, 26f);
            kindText = Label(root, "Kind", "", 13f, muted, bodyFont, TextAlignmentOptions.Left);
            PlaceTop(kindText.rectTransform, 12f, 34f, inner, 18f);

            RectTransform healthBar = Box(root, "HealthBar", BarBack);
            PlaceTop(healthBar, 12f, 56f, inner, 20f);
            healthFillRect = Box(healthBar, "Fill", allyColor);
            healthFill = healthFillRect.GetComponent<Image>();
            SetFill(healthFillRect, 1f);
            healthText = Label(healthBar, "Value", "", 14f, Color.white, bodyFont, TextAlignmentOptions.Center);
            Stretch(healthText.rectTransform);
            healthRegenText = Label(healthBar, "Regen", "", 12f, cream, bodyFont, TextAlignmentOptions.Right);
            Stretch(healthRegenText.rectTransform);
            healthRegenText.rectTransform.offsetMax = new Vector2(-6f, 0f);

            manaBar = Box(root, "ManaBar", BarBack);
            PlaceTop(manaBar, 12f, 80f, inner, 14f);
            manaFillRect = Box(manaBar, "Fill", manaColor);
            SetFill(manaFillRect, 1f);
            manaText = Label(manaBar, "Value", "", 11f, Color.white, bodyFont, TextAlignmentOptions.Center);
            Stretch(manaText.rectTransform);

            const float top = 102f, row = 22f, col = inner / 2f;
            damageValue = Stat(root, "Damage", 12f, top, col);
            armorValue = Stat(root, "Armor", 12f + col, top, col);
            attackValue = Stat(root, "Attack time", 12f, top + row, col);
            resistValue = Stat(root, "Magic resist", 12f + col, top + row, col);
            rangeValue = Stat(root, "Attack range", 12f, top + row * 2f, col);
            speedValue = Stat(root, "Move speed", 12f + col, top + row * 2f, col);
        }

        private void Update()
        {
            PlayerCommander commander = PlayerCommander.Instance;
            Unit unit = commander != null ? commander.SelectedUnit : null;
            if (unit != shown)
                Show(unit);

            if (group != null)
                group.alpha = Mathf.MoveTowards(group.alpha, shown != null ? 1f : 0f, Time.unscaledDeltaTime * 6f);
            if (shown == null)
                return;

            healthText.SetText("{0:0} / {1:0}", Mathf.Ceil(shown.Health), shown.MaxHealth);
            healthRegenText.SetText(shown.HealthRegen > 0.05f ? "+{0:1}" : "", shown.HealthRegen);
            SetFill(healthFillRect, shown.HealthFraction);

            bool hasMana = shown.MaxMana > 0f;
            if (manaBar.gameObject.activeSelf != hasMana)
                manaBar.gameObject.SetActive(hasMana);
            if (hasMana)
            {
                manaText.SetText("{0:0} / {1:0}", Mathf.Floor(shown.Mana), shown.MaxMana);
                SetFill(manaFillRect, shown.ManaFraction);
            }

            UnitStats stats = shown.BaseStats;
            if (stats != null && stats.damageMax > 0f)
            {
                float mult = shown.DamageMultiplier;
                damageValue.SetText("{0:0}-{1:0}", (stats.damageMin + shown.BonusDamage) * mult,
                    (stats.damageMax + shown.BonusDamage) * mult);
                attackValue.SetText("{0:2} s", shown.AttackInterval);
                rangeValue.SetText("{0:1}", shown.AttackRange);
            }
            else
            {
                damageValue.SetText("-");
                attackValue.SetText("-");
                rangeValue.SetText("-");
            }
            armorValue.SetText("{0:1}", shown.Armor);
            resistValue.SetText("{0:0}%", shown.MagicResist * 100f);
            speedValue.SetText(shown.IsStructure ? "-" : "{0:1}", shown.MoveSpeed);
        }

        /// <summary>Сменить юнит: имя, сторона, цвет полоски — то, что не меняется каждый кадр.</summary>
        private void Show(Unit unit)
        {
            shown = unit;
            if (unit == null)
                return;

            Hero hero = unit.IsHero ? unit.GetComponent<Hero>() : null;
            string title = hero != null && hero.Definition != null ? hero.Definition.heroName : unit.DisplayName;
            if (string.IsNullOrEmpty(title))
                title = unit.name.Replace("(Clone)", string.Empty).Trim();
            nameText.SetText(title);

            MatchManager match = MatchManager.Instance;
            TeamSide local = match != null ? match.LocalTeam : TeamSide.Dawn;
            string side = unit.Team switch
            {
                TeamSide.Neutral => "Neutral",
                _ when unit.Team == local => "Ally",
                _ => "Enemy"
            };
            string team = unit.Team switch { TeamSide.Dawn => " · Dawn", TeamSide.Dusk => " · Dusk", _ => string.Empty };
            string kind = unit.Kind switch
            {
                UnitKind.Hero => "hero",
                UnitKind.Creep => "creep",
                UnitKind.Tower => "tower",
                UnitKind.Barracks => "barracks",
                UnitKind.Ancient => "ancient",
                UnitKind.Soul => "soul",
                _ => "unit"
            };
            // Уровень чужих героев у клиента не приходит с сервера — показываем его только там, где он точный.
            string level = hero != null && !unit.IsReplica ? $" · Lv {hero.Level}" : string.Empty;
            kindText.SetText($"{side} {kind}{team}{level}");
            kindText.color = unit.Team == TeamSide.Dawn ? dawnColor : unit.Team == TeamSide.Dusk ? duskColor : neutralColor;

            healthFill.color = unit.Team == TeamSide.Neutral ? neutralColor : unit.Team == local ? allyColor : enemyColor;
        }

        // ---------------- Построение ----------------

        private TMP_Text Stat(Transform parent, string caption, float x, float y, float width)
        {
            TMP_Text label = Label(parent, caption, caption, 13f, muted, bodyFont, TextAlignmentOptions.Left);
            PlaceTop(label.rectTransform, x, y, width - 8f, 20f);
            TMP_Text value = Label(parent, caption + " Value", "", 15f, cream, bodyFont, TextAlignmentOptions.Right);
            PlaceTop(value.rectTransform, x, y, width - 8f, 20f);
            return value;
        }

        private static void SetFill(RectTransform fill, float fraction)
        {
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = new Vector2(Mathf.Clamp01(fraction), 1f);
            fill.offsetMin = fill.offsetMax = Vector2.zero;
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }

        /// <summary>Позиция от левого верхнего угла родителя.</summary>
        private static void PlaceTop(RectTransform rt, float x, float y, float width, float height)
        {
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.anchoredPosition = new Vector2(x, -y);
            rt.sizeDelta = new Vector2(width, height);
        }

        private static RectTransform Box(Transform parent, string name, Color color)
        {
            var go = new GameObject(name, typeof(RectTransform), typeof(Image));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            var image = go.GetComponent<Image>();
            image.color = color;
            image.raycastTarget = false;
            return rt;
        }

        private static TMP_Text Label(Transform parent, string name, string text, float size, Color color, TMP_FontAsset font,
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
    }
}
