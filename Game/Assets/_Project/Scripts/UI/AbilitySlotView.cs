using LastStand.Abilities;
using LastStand.Controls;
using LastStand.Core;
using LastStand.Heroes;
using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace LastStand.UI
{
    /// <summary>
    /// Слот способности в HUD: иконка в золотой рамке, перезарядка (затемнение по кругу и секунды), стоимость маны,
    /// уровни, клавиша, подсказка. Состояния видны сразу: готова — яркая рамка; перезарядка — затемнение и число;
    /// не хватает маны — синий оттенок и красная «таблетка»; не изучена — серая; прицеливание — пульсирующее свечение;
    /// снова готова — короткая вспышка.
    /// </summary>
    public sealed class AbilitySlotView : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler, IPointerClickHandler
    {
        [SerializeField] private Image icon;
        [SerializeField] private Image cooldownOverlay;
        [SerializeField] private TMP_Text cooldownText;
        [SerializeField] private TMP_Text hotkeyText;
        [SerializeField] private TMP_Text manaText;
        [SerializeField] private Image glow;
        [SerializeField] private Image frame;
        [SerializeField] private Image keyBadge;
        [SerializeField] private Image manaPill;
        [Tooltip("Подложка кнопки «+» (тёмная плашка с золотой каймой, как у клавиши).")]
        [SerializeField] private Sprite learnSprite;
        [SerializeField] private Image[] levelPips;
        [SerializeField] private UiTheme theme;

        private static readonly Color NoManaTint = new Color(0.42f, 0.52f, 1f, 1f);
        private static readonly Color DisabledTint = new Color(0.36f, 0.36f, 0.42f, 1f);
        private static readonly Color ManaColor = new Color(0.16f, 0.33f, 0.74f, 0.96f);
        private static readonly Color NoManaColor = new Color(0.72f, 0.2f, 0.22f, 0.96f);
        private static readonly Color PipEmpty = new Color(0.14f, 0.15f, 0.21f, 1f);
        private static readonly Color FrameIdle = new Color(0.93f, 0.93f, 0.93f, 1f);
        private static readonly Color FrameDim = new Color(0.62f, 0.6f, 0.62f, 1f);
        private static readonly Color FrameLocked = new Color(0.45f, 0.45f, 0.5f, 1f);

        private float lastCooldown;

        private HeroAbilities abilities;
        private HeroProgression progression;
        private GameObject learnBadge;
        private int index;
        private bool hovered;
        private float flash;

        private void OnEnable() => GameSettings.Changed += RefreshHotkey;
        private void OnDisable() => GameSettings.Changed -= RefreshHotkey;
        private void RefreshHotkey() => hotkeyText.SetText(HeroAbilities.Hotkey(index));

        public void Bind(HeroAbilities heroAbilities, int slotIndex)
        {
            abilities = heroAbilities;
            progression = heroAbilities != null ? heroAbilities.GetComponent<HeroProgression>() : null;
            index = slotIndex;
            EnsureLearnBadge();
            hotkeyText.SetText(HeroAbilities.Hotkey(slotIndex));
            AbilitySlot slot = abilities != null ? abilities[slotIndex] : null;
            icon.sprite = slot?.Definition != null ? slot.Definition.icon : null;
            icon.enabled = icon.sprite != null;
            for (int i = 0; i < levelPips.Length; i++)
                levelPips[i].gameObject.SetActive(slot?.Definition != null && i < slot.Definition.maxLevel);
        }

        public void FlashCast() => flash = 1f;

        /// <summary>Кнопка «+» изучения способности (создаётся кодом, HUD.prefab пересобирать не нужно).</summary>
        private void EnsureLearnBadge()
        {
            if (learnBadge != null)
                return;
            var go = new GameObject("LearnBadge", typeof(RectTransform), typeof(Image), typeof(Button));
            var rt = (RectTransform)go.transform;
            rt.SetParent(transform, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 0f);
            rt.sizeDelta = learnSprite != null ? new Vector2(36f, 25f) : new Vector2(30f, 26f);
            rt.anchoredPosition = new Vector2(0f, 6f);
            var badgeImage = go.GetComponent<Image>();
            badgeImage.sprite = learnSprite;
            badgeImage.color = learnSprite != null ? Color.white : theme != null ? theme.gold : new Color(0.91f, 0.77f, 0.51f);

            var labelGo = new GameObject("Plus", typeof(RectTransform));
            var labelRt = (RectTransform)labelGo.transform;
            labelRt.SetParent(rt, false);
            labelRt.anchorMin = Vector2.zero;
            labelRt.anchorMax = Vector2.one;
            labelRt.offsetMin = labelRt.offsetMax = Vector2.zero;
            var plus = labelGo.AddComponent<TextMeshProUGUI>();
            if (theme != null && theme.titleFont != null) plus.font = theme.titleFont;
            plus.SetText("+");
            plus.fontSize = 24f;
            plus.alignment = TextAlignmentOptions.Center;
            plus.color = learnSprite != null
                ? (theme != null ? theme.goldLight : new Color(0.99f, 0.9f, 0.69f))
                : new Color(0.08f, 0.09f, 0.13f);
            labelRt.offsetMin = new Vector2(0f, 1f); // «+» в шрифте сидит низковато
            plus.raycastTarget = false;

            go.GetComponent<Button>().onClick.AddListener(() =>
            {
                if (PlayerCommander.Instance != null) PlayerCommander.Instance.LearnAbility(index);
            });
            learnBadge = go;
            go.SetActive(false);
        }

        private void Update()
        {
            if (abilities == null)
            {
                if (learnBadge != null && learnBadge.activeSelf) learnBadge.SetActive(false);
                return;
            }

            AbilitySlot slot = abilities[index];

            // «+» над иконкой: есть очко умений и способность можно изучить (также Ctrl + клавиша).
            bool canLearn = progression != null && progression.CanLevelAbility(index);
            if (learnBadge != null)
            {
                if (learnBadge.activeSelf != canLearn) learnBadge.SetActive(canLearn);
                if (canLearn)
                    learnBadge.transform.localScale = Vector3.one * (1f + 0.08f * Mathf.Sin(Time.unscaledTime * 5f));
            }
            bool learned = slot.IsLearned;
            AbilityCastError error = abilities.CanCast(index);

            float cd = slot.CooldownRemaining;
            cooldownOverlay.fillAmount = cd > 0f ? slot.CooldownFraction : 0f;
            if (cd > 0f)
            {
                if (!cooldownText.gameObject.activeSelf) cooldownText.gameObject.SetActive(true);
                if (cd >= 1f) cooldownText.SetText("{0:0}", Mathf.Ceil(cd));
                else cooldownText.SetText("{0:1}", cd);
            }
            else if (cooldownText.gameObject.activeSelf)
                cooldownText.gameObject.SetActive(false);

            // Способность только что перезарядилась — короткая вспышка, чтобы это было заметно краем глаза.
            if (lastCooldown > 0f && cd <= 0f && learned)
                flash = Mathf.Max(flash, 0.8f);
            lastCooldown = cd;

            float mana = slot.ManaCost;
            bool showMana = learned && mana > 0f;
            GameObject pillGo = manaPill != null ? manaPill.gameObject : manaText.gameObject;
            if (pillGo.activeSelf != showMana) pillGo.SetActive(showMana);
            if (showMana)
            {
                manaText.SetText("{0:0}", mana);
                if (manaPill != null) manaPill.color = error == AbilityCastError.NotEnoughMana ? NoManaColor : ManaColor;
            }

            Color tint = Color.white;
            if (!learned) tint = DisabledTint;
            else if (error == AbilityCastError.NotEnoughMana) tint = NoManaTint;
            else if (error == AbilityCastError.Silenced || error == AbilityCastError.Stunned || error == AbilityCastError.Dead) tint = DisabledTint;
            icon.color = Color.Lerp(icon.color, tint, 1f - Mathf.Exp(-14f * Time.unscaledDeltaTime));

            Color pipOn = theme != null ? theme.goldLight : Color.white;
            for (int i = 0; i < levelPips.Length; i++)
                levelPips[i].color = i < slot.Level ? pipOn : PipEmpty;

            // Подсветка: прицеливание (пульсирует), наведение мышью, вспышка при касте и при готовности.
            PlayerCommander commander = PlayerCommander.Instance;
            bool targeting = commander != null && commander.TargetingSlot == index;
            flash = Mathf.Max(0f, flash - Time.unscaledDeltaTime * 2.2f);
            float target = targeting ? 0.75f + 0.25f * Mathf.Sin(Time.unscaledTime * 7f)
                : hovered && error == AbilityCastError.None ? 0.4f : 0f;
            float glowAlpha = Mathf.Max(target, flash);
            Color g = theme != null ? theme.goldLight : Color.white;
            g.a = Mathf.Lerp(glow.color.a, glowAlpha, 1f - Mathf.Exp(-16f * Time.unscaledDeltaTime));
            glow.color = g;

            Color frameColor = !learned ? FrameLocked
                : targeting || flash > 0.05f ? Color.white
                : cd > 0f || (error != AbilityCastError.None && error != AbilityCastError.Passive) ? FrameDim
                : FrameIdle;
            frame.color = Color.Lerp(frame.color, frameColor, 1f - Mathf.Exp(-14f * Time.unscaledDeltaTime));
            if (keyBadge != null)
                keyBadge.color = learned ? Color.white : new Color(0.6f, 0.6f, 0.65f, 1f);
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            hovered = true;
            if (abilities != null)
            {
                AbilitySlot slot = abilities[index];
                if (slot.Definition != null)
                    TooltipView.Show(slot.Definition, Mathf.Max(1, slot.Level), HeroAbilities.Hotkey(index), (RectTransform)transform);
            }
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            hovered = false;
            TooltipView.Hide();
        }

        public void OnPointerClick(PointerEventData eventData)
        {
            if (eventData.button == PointerEventData.InputButton.Left && PlayerCommander.Instance != null)
                PlayerCommander.Instance.BeginAbility(index);
        }
    }
}
