using LastStand.Core;
using LastStand.Heroes;
using LastStand.Match;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace LastStand.UI
{
    /// <summary>
    /// Плашка «Путь души» вверху экрана, пока герой игрока мёртв: что с душой, сколько даст святилище,
    /// далеко ли ближайшее и через сколько возрождение. Создаётся из кода (Attach) на Canvas HUD.
    /// </summary>
    public sealed class SoulHudView : MonoBehaviour
    {
        private const float Width = 520f;
        private const float Height = 60f;
        private const float TopOffset = 196f;
        private static readonly Color PanelColor = new Color(0.03f, 0.05f, 0.09f, 0.78f);
        private static readonly Color SoulColor = new Color(0.55f, 0.95f, 1f);

        private CanvasGroup group;
        private TextMeshProUGUI title;
        private TextMeshProUGUI details;
        private Color muted;
        private Color danger;
        private int shownDistance = int.MinValue;
        private int shownRespawn = int.MinValue;

        /// <summary>Создать плашку на Canvas HUD (повторный вызов вернёт уже созданную).</summary>
        public static SoulHudView Attach()
        {
            var hud = FindAnyObjectByType<HeroHudView>();
            Canvas canvas = hud != null ? hud.GetComponentInParent<Canvas>() : FindAnyObjectByType<Canvas>();
            if (canvas == null)
            {
                Debug.LogWarning("[UI] Нет Canvas HUD — плашка Пути души не создана.");
                return null;
            }
            canvas = canvas.rootCanvas;
            var existing = canvas.GetComponentInChildren<SoulHudView>(true);
            if (existing != null)
                return existing;

            var go = new GameObject("Soul Path", typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(canvas.transform, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = new Vector2(0f, -TopOffset);
            rt.sizeDelta = new Vector2(Width, Height);
            var view = go.AddComponent<SoulHudView>();
            view.Build(hud != null ? hud.Theme : null);
            return view;
        }

        private void Build(UiTheme theme)
        {
            TMP_FontAsset titleFont = theme != null ? theme.titleFont : null;
            TMP_FontAsset bodyFont = theme != null && theme.bodyFont != null ? theme.bodyFont : titleFont;
            Color goldDim = theme != null ? theme.goldDim : new Color(0.66f, 0.5f, 0.27f);
            muted = theme != null ? theme.cream : new Color(0.933f, 0.878f, 0.761f);
            danger = theme != null ? theme.enemyHealth : new Color(0.88f, 0.29f, 0.3f);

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

            title = Label("Title", 18f, SoulColor, titleFont, new Vector2(0f, -7f), 24f);
            details = Label("Details", 14f, muted, bodyFont, new Vector2(0f, -33f), 20f);
        }

        private TextMeshProUGUI Label(string name, float size, Color color, TMP_FontAsset font, Vector2 position, float height)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(transform, false);
            rt.anchorMin = rt.anchorMax = new Vector2(0.5f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.anchoredPosition = position;
            rt.sizeDelta = new Vector2(Width - 24f, height);
            var text = go.AddComponent<TextMeshProUGUI>();
            if (font != null) text.font = font;
            text.fontSize = size;
            text.color = color;
            text.alignment = TextAlignmentOptions.Center;
            text.textWrappingMode = TextWrappingModes.NoWrap;
            text.overflowMode = TextOverflowModes.Ellipsis;
            text.raycastTarget = false;
            return text;
        }

        private void Update()
        {
            MatchManager match = MatchManager.Instance;
            Unit unit = match != null ? match.LocalHero : null;
            Hero hero = unit != null ? unit.GetComponent<Hero>() : null;
            SoulState state = SoulPath.StateOf(unit);
            bool show = hero != null && hero.IsRespawning && state != SoulState.None && match.Phase != MatchPhase.Ended;
            group.alpha = Mathf.MoveTowards(group.alpha, show ? 1f : 0f, Time.unscaledDeltaTime * 4f);
            if (!show)
                return;

            int respawn = Mathf.CeilToInt(hero.RespawnRemaining);
            switch (state)
            {
                case SoulState.Wandering:
                {
                    SoulPathSettings settings = SoulPath.Instance != null ? SoulPath.Instance.Settings : null;
                    float reduction = settings != null ? settings.respawnReduction : 0.3f;
                    int bonus = Mathf.RoundToInt(hero.RespawnTotal * reduction);
                    title.color = SoulColor;
                    title.SetText("SOUL PATH  -  REACH A FOREST SHRINE: RESPAWN -{0}S", bonus);
                    HeroSoul soul = SoulPath.SoulOf(unit);
                    int distance = soul != null && SoulPath.TryNearestShrine(soul.Unit.Position, out Vector3 shrine)
                        ? Mathf.RoundToInt(CombatMath.FlatDistance(soul.Unit.Position, shrine))
                        : -1;
                    // Строка с клавишей собирается только при изменении чисел.
                    if (distance != shownDistance || respawn != shownRespawn)
                    {
                        shownDistance = distance;
                        shownRespawn = respawn;
                        details.SetText(distance >= 0
                            ? $"Nearest shrine {distance} m  ·  respawn in {respawn}s  ·  hold {KeyBindings.Label(GameAction.CenterCamera)} to find your soul"
                            : $"Respawn in {respawn}s");
                    }
                    break;
                }
                case SoulState.Blessed:
                    shownDistance = int.MinValue;
                    title.color = SoulColor;
                    title.SetText("SHRINE BLESSING");
                    details.SetText("Respawn in {0}s", respawn);
                    break;
                case SoulState.Destroyed:
                    shownDistance = int.MinValue;
                    title.color = danger;
                    title.SetText("YOUR SOUL WAS DESTROYED");
                    details.SetText("Respawn in {0}s", respawn);
                    break;
            }
        }
    }
}
