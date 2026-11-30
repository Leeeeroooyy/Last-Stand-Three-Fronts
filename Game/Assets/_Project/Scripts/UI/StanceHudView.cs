using LastStand.Abilities;
using LastStand.Core;
using LastStand.Match;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace LastStand.UI
{
    /// <summary>
    /// Значок текущей стойки героя (A / B / C) справа от слота ультимейта в HUD.
    /// Строится кодом поверх HUD при загрузке сцены с <see cref="HeroHudView"/> (пересборка HUD.prefab не нужна).
    /// Виден только у героя со стойками (<see cref="HeroStance"/>); обновляется по событию смены стойки.
    /// </summary>
    public sealed class StanceHudView : MonoBehaviour
    {
        private const float BadgeWidth = 76f;
        private const float BadgeHeight = 86f;
        private const float Gap = 14f;

        private static readonly Color PanelColor = new Color(0.055f, 0.07f, 0.11f, 0.9f);

        private GameObject badge;
        private Image accent;
        private TMP_Text letter;
        private TMP_Text stanceName;
        private Unit boundUnit;
        private HeroStance stance;

        // ---------------- Автоподключение ----------------

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => SceneManager.sceneLoaded -= OnSceneLoaded;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void Subscribe()
        {
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
        }

        // Подстраховка для первой сцены (повторный вызов ничего не создаёт).
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.AfterSceneLoad)]
        private static void AttachToFirstScene() => Attach();

        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => Attach();

        /// <summary>Создать значок стойки у HUD героя (если HUD есть в сцене и значка ещё нет).</summary>
        public static StanceHudView Attach()
        {
            var hud = FindAnyObjectByType<HeroHudView>();
            if (hud == null)
                return null;
            var existing = hud.GetComponentInChildren<StanceHudView>(true);
            if (existing != null)
                return existing;

            AbilitySlotView[] slots = hud.GetComponentsInChildren<AbilitySlotView>(true);
            if (slots.Length == 0)
                return null;
            var anchorSlot = (RectTransform)slots[slots.Length - 1].transform;

            var go = new GameObject("Stance Badge", typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(anchorSlot.parent, false);
            rt.anchorMin = anchorSlot.anchorMin;
            rt.anchorMax = anchorSlot.anchorMax;
            rt.pivot = new Vector2(0f, 0.5f);
            rt.anchoredPosition = anchorSlot.anchoredPosition +
                                  new Vector2(anchorSlot.rect.width * (1f - anchorSlot.pivot.x) + Gap, 0f);
            rt.sizeDelta = new Vector2(BadgeWidth, BadgeHeight);

            var view = go.AddComponent<StanceHudView>();
            view.Build(hud.Theme);
            return view;
        }

        // ---------------- Построение ----------------

        private void Build(UiTheme theme)
        {
            TMP_FontAsset titleFont = theme != null ? theme.titleFont : null;
            TMP_FontAsset bodyFont = theme != null && theme.bodyFont != null ? theme.bodyFont : titleFont;
            Color muted = theme != null ? theme.textMuted : new Color(0.66f, 0.71f, 0.78f);
            Color cream = theme != null ? theme.cream : new Color(0.933f, 0.878f, 0.761f);
            Color goldDim = theme != null ? theme.goldDim : new Color(0.66f, 0.5f, 0.27f);

            badge = new GameObject("Panel", typeof(RectTransform), typeof(Image));
            var panel = (RectTransform)badge.transform;
            panel.SetParent(transform, false);
            Stretch(panel);
            var background = badge.GetComponent<Image>();
            background.color = PanelColor;
            background.raycastTarget = false;
            var outline = badge.AddComponent<Outline>();
            goldDim.a = 0.75f;
            outline.effectColor = goldDim;
            outline.effectDistance = new Vector2(1f, -1f);

            var accentGo = new GameObject("Accent", typeof(RectTransform), typeof(Image));
            var accentRt = (RectTransform)accentGo.transform;
            accentRt.SetParent(panel, false);
            accentRt.anchorMin = new Vector2(0f, 1f);
            accentRt.anchorMax = new Vector2(1f, 1f);
            accentRt.pivot = new Vector2(0.5f, 1f);
            accentRt.anchoredPosition = Vector2.zero;
            accentRt.sizeDelta = new Vector2(0f, 4f);
            accent = accentGo.GetComponent<Image>();
            accent.raycastTarget = false;

            TMP_Text caption = Label(panel, "Caption", "STANCE", 11f, muted, bodyFont);
            Place(caption.rectTransform, -8f, 18f);
            letter = Label(panel, "Letter", "B", 34f, Color.white, titleFont);
            Place(letter.rectTransform, -42f, 40f);
            stanceName = Label(panel, "Name", "", 11f, cream, bodyFont);
            Place(stanceName.rectTransform, -68f, 18f);

            badge.SetActive(false);
        }

        private static void Stretch(RectTransform rt)
        {
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = rt.offsetMax = Vector2.zero;
        }

        /// <summary>Строка во всю ширину значка: y — центр от верхнего края (отрицательный), height — высота.</summary>
        private static void Place(RectTransform rt, float y, float height)
        {
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(0f, y);
            rt.sizeDelta = new Vector2(0f, height);
        }

        private static TMP_Text Label(Transform parent, string name, string text, float size, Color color, TMP_FontAsset font)
        {
            var go = new GameObject(name, typeof(RectTransform));
            go.transform.SetParent(parent, false);
            var t = go.AddComponent<TextMeshProUGUI>();
            if (font != null) t.font = font;
            t.fontSize = size;
            t.color = color;
            t.alignment = TextAlignmentOptions.Center;
            t.textWrappingMode = TextWrappingModes.NoWrap;
            t.overflowMode = TextOverflowModes.Overflow;
            t.raycastTarget = false;
            t.SetText(text);
            return t;
        }

        // ---------------- Привязка к герою ----------------

        private void OnDisable() => Bind(null);

        private void Update()
        {
            MatchManager match = MatchManager.Instance;
            Unit player = match != null ? match.PlayerHero : null;
            if (player != boundUnit)
                Bind(player);
        }

        private void Bind(Unit unit)
        {
            if (stance != null)
                stance.Changed -= OnStanceChanged;
            boundUnit = unit;
            stance = unit != null ? unit.GetComponent<HeroStance>() : null;
            if (stance != null)
            {
                stance.Changed += OnStanceChanged;
                OnStanceChanged(stance);
            }
            if (badge != null && badge.activeSelf != (stance != null))
                badge.SetActive(stance != null);
        }

        private void OnStanceChanged(HeroStance s)
        {
            if (s == null || letter == null)
                return;
            Color color = s.ColorOf(s.Current);
            accent.color = color;
            letter.color = color;
            letter.SetText(HeroStance.LetterOf(s.Current));
            stanceName.SetText(s.NameOf(s.Current));
        }
    }
}
