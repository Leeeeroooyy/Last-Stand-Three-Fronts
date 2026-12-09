using System.Collections.Generic;
using LastStand.Abilities;
using LastStand.Audio;
using LastStand.Core;
using LastStand.Heroes;
using LastStand.Match;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace LastStand.UI
{
    /// <summary>
    /// Экран выбора героя (шаблон): сетка карточек из HeroRoster, справа — описание выбранного героя,
    /// его характеристики и четыре способности (клик по иконке показывает описание способности).
    /// Заготовки без HeroDefinition отображаются закрытыми «COMING SOON».
    /// </summary>
    public sealed class HeroSelectView : MonoBehaviour
    {
        [SerializeField] private CanvasGroup group;
        [SerializeField] private HeroRoster roster;
        [SerializeField] private RectTransform grid;
        [SerializeField] private GameObject cardTemplate;
        [SerializeField] private Sprite lockedPortrait;

        [Header("Описание")]
        [SerializeField] private Image portrait;
        [SerializeField] private TMP_Text heroName;
        [SerializeField] private TMP_Text heroTitle;
        [SerializeField] private TMP_Text roleTag;
        [SerializeField] private TMP_Text lore;
        [SerializeField] private TMP_Text stats;
        [SerializeField] private Button[] abilityButtons;
        [SerializeField] private TMP_Text abilityName;
        [SerializeField] private TMP_Text abilityText;

        [Header("Кнопки")]
        [SerializeField] private Button lockIn;
        [SerializeField] private TMP_Text lockInLabel;
        [SerializeField] private Button back;
        [SerializeField] private AudioLibrary audioLibrary;
        [SerializeField] private UiTheme theme;

        private readonly List<(Button button, Image frame)> cards = new List<(Button, Image)>();
        private HeroRoster.Entry selected;

        public CanvasGroup Group => group;
        public Button BackButton => back;
        public Button LockInButton => lockIn;
        /// <summary>Все герои экрана выбора (по сети герой передаётся именем и ищется здесь).</summary>
        public HeroRoster Roster => roster;

        private void Awake()
        {
            cardTemplate.SetActive(false);
            BuildCards();
            for (int i = 0; i < abilityButtons.Length; i++)
            {
                int slot = i;
                abilityButtons[i].onClick.AddListener(() => { Click(); ShowAbility(slot); });
            }
            HeroRoster.Entry first = null;
            foreach (HeroRoster.Entry e in roster.heroes)
                if (e.Available) { first = e; break; }
            Select(first ?? (roster.heroes.Length > 0 ? roster.heroes[0] : null), silent: true);
        }

        private void OnEnable()
        {
            GameSettings.Changed += RefreshHotkeys;
            RefreshHotkeys();
        }

        private void OnDisable() => GameSettings.Changed -= RefreshHotkeys;

        private void RefreshHotkeys()
        {
            for (int i = 0; i < abilityButtons.Length; i++)
            {
                Transform key = FindDeep(abilityButtons[i].transform, "Key");
                if (key != null && key.TryGetComponent(out TMP_Text text))
                    text.SetText(HeroAbilities.Hotkey(i));
            }
        }

        private void BuildCards()
        {
            foreach (HeroRoster.Entry entry in roster.heroes)
            {
                GameObject card = Instantiate(cardTemplate, grid);
                card.name = entry.Name;
                card.SetActive(true);
                card.transform.Find("Name").GetComponent<TMP_Text>().SetText(entry.Name.ToUpperInvariant());
                card.transform.Find("Role").GetComponent<TMP_Text>().SetText(entry.Available
                    ? entry.Role.ToString().ToUpperInvariant()
                    : $"{entry.Role.ToString().ToUpperInvariant()}  ·  COMING SOON");
                var art = card.transform.Find("Portrait").GetComponent<Image>();
                art.sprite = entry.Portrait != null ? entry.Portrait : lockedPortrait;
                // Будущие герои видны, но приглушены.
                art.color = entry.Available ? Color.white : new Color(0.55f, 0.55f, 0.62f, 1f);
                var button = card.GetComponent<Button>();
                HeroRoster.Entry captured = entry;
                button.onClick.AddListener(() => Select(captured));
                cards.Add((button, card.transform.Find("Frame").GetComponent<Image>()));
            }
        }

        private void Select(HeroRoster.Entry entry, bool silent = false)
        {
            if (entry == null)
                return;
            if (!silent) Click();
            selected = entry;
            for (int i = 0; i < cards.Count; i++)
                cards[i].frame.color = roster.heroes[i] == entry ? theme.goldLight : new Color(0.55f, 0.5f, 0.42f, 1f);

            bool ok = entry.Available;
            portrait.sprite = entry.Portrait != null ? entry.Portrait : lockedPortrait;
            portrait.color = ok ? Color.white : new Color(0.7f, 0.7f, 0.76f, 1f);
            heroName.SetText(entry.Name.ToUpperInvariant());
            heroTitle.SetText(entry.Title);
            roleTag.SetText(entry.Role.ToString().ToUpperInvariant());
            lore.SetText(string.IsNullOrEmpty(entry.Lore) ? "—" : entry.Lore);

            if (ok)
            {
                var s = entry.hero.stats;
                stats.SetText($"HEALTH {s.maxHealth:0}   ·   MANA {s.maxMana:0}   ·   DAMAGE {s.damageMin:0}–{s.damageMax:0}   ·   ARMOR {s.armor:0}   ·   SPEED {s.moveSpeed:0.0}");
            }
            else
                stats.SetText("IN DEVELOPMENT");

            for (int i = 0; i < abilityButtons.Length; i++)
            {
                AbilityDefinition def = ok && entry.hero.abilities != null && i < entry.hero.abilities.Length ? entry.hero.abilities[i] : null;
                var icon = FindDeep(abilityButtons[i].transform, "Icon").GetComponent<Image>();
                icon.sprite = def != null ? def.icon : null;
                icon.enabled = def != null;
                abilityButtons[i].interactable = def != null;
            }
            ShowAbility(0);

            lockIn.interactable = ok;
            lockInLabel.SetText(ok ? "LOCK IN" : "LOCKED");
        }

        /// <summary>Дочерний объект на любой глубине (иконка лежит внутри маски, клавиша — внутри плашки).</summary>
        private static Transform FindDeep(Transform root, string name)
        {
            if (root.name == name) return root;
            for (int i = 0; i < root.childCount; i++)
            {
                Transform found = FindDeep(root.GetChild(i), name);
                if (found != null) return found;
            }
            return null;
        }

        /// <summary>Выбранная способность светится, как способность в прицеливании в HUD матча.</summary>
        private void HighlightAbility(int selectedSlot)
        {
            for (int i = 0; i < abilityButtons.Length; i++)
            {
                Transform glow = FindDeep(abilityButtons[i].transform, "Glow");
                if (glow == null || !glow.TryGetComponent(out Image img)) continue;
                Color c = img.color;
                c.a = i == selectedSlot && abilityButtons[i].interactable ? 0.7f : 0f;
                img.color = c;
            }
        }

        private void ShowAbility(int slot)
        {
            HighlightAbility(slot);
            AbilityDefinition def = selected != null && selected.Available && selected.hero.abilities != null &&
                                    slot < selected.hero.abilities.Length ? selected.hero.abilities[slot] : null;
            if (def == null)
            {
                abilityName.SetText(string.Empty);
                abilityText.SetText(string.Empty);
                return;
            }
            abilityName.SetText($"{def.displayName.ToUpperInvariant()}  <size=70%><color=#B9A27A>[{HeroAbilities.Hotkey(slot)}]</color></size>");
            abilityText.SetText(def.GetTooltip(1));
        }

        /// <summary>Записывает выбор для следующего матча. false — выбран недоступный герой.</summary>
        public bool Confirm()
        {
            if (selected == null || !selected.Available)
                return false;
            MatchSetup.SelectedHero = selected.hero;
            MatchSetup.Roster = roster;
            return true;
        }

        private void Click()
        {
            if (audioLibrary != null)
                GameAudio.Play2D(audioLibrary.uiClick, 0.6f);
        }
    }
}
