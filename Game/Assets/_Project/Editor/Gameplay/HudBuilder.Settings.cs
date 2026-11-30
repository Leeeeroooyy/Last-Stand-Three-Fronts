using LastStand.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using U = LastStand.EditorTools.Gameplay.EditorAssetUtil;

namespace LastStand.EditorTools.Gameplay
{
    /// <summary>Окно настроек (общее для меню и паузы), меню паузы, счётчик FPS.</summary>
    public sealed partial class HudBuilder
    {
        private const float RowWidth = 980f;
        private const float RowHeight = 56f;

        private static readonly string[] SettingsTabs = { "GRAPHICS", "AUDIO", "GAMEPLAY", "INTERFACE", "CONTROLS" };

        /// <summary>Окно настроек с вкладками и шаблонами строк. Компонент — на затемнении, которое и показывается.</summary>
        private SettingsView BuildSettingsWindow(Transform root)
        {
            (RectTransform panel, CanvasGroup group) = Modal(root, "Settings", "SETTINGS", new Vector2(1180f, 880f));
            Transform p = panel;

            // Вкладки
            var tabs = new Button[SettingsTabs.Length];
            var markers = new Image[SettingsTabs.Length];
            for (int i = 0; i < SettingsTabs.Length; i++)
            {
                float x = (i - (SettingsTabs.Length - 1) * 0.5f) * 210f;
                tabs[i] = MakeButton(p, "Tab " + SettingsTabs[i], SettingsTabs[i], new Vector2(x, 258f), new Vector2(196f, 54f), 16f);
                markers[i] = Img(tabs[i].transform, "Marker", "thin_bar_fill.png", Theme.goldLight, new Vector2(0f, -34f), new Vector2(150f, 4f));
            }
            HairLine(p, new Vector2(0f, 440f + 214f), 1040f); // от нижнего края панели высотой 880

            // Область строк с прокруткой (вкладка управления длиннее окна)
            RectTransform viewport = Rect("Viewport", p, new Vector2(0.5f, 0.5f), new Vector2(0f, -50f), new Vector2(RowWidth + 60f, 520f));
            viewport.gameObject.AddComponent<RectMask2D>();
            var hit = viewport.gameObject.AddComponent<Image>(); // прозрачная — ловит колесо мыши между строками
            hit.color = new Color(0f, 0f, 0f, 0f);
            RectTransform content = Rect("Content", viewport, new Vector2(0.5f, 1f), Vector2.zero, new Vector2(RowWidth, 520f), new Vector2(0.5f, 1f));
            content.gameObject.AddComponent<ContentSizeFitter>().verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            var scroll = viewport.gameObject.AddComponent<ScrollRect>();
            scroll.content = content;
            scroll.viewport = viewport;
            scroll.horizontal = false;
            scroll.movementType = ScrollRect.MovementType.Clamped;
            scroll.scrollSensitivity = 36f;
            scroll.inertia = false;
            scroll.verticalScrollbar = BuildScrollbar(viewport);
            scroll.verticalScrollbarVisibility = ScrollRect.ScrollbarVisibility.AutoHide;
            var layout = content.gameObject.AddComponent<VerticalLayoutGroup>();
            layout.spacing = 6f;
            layout.childAlignment = TextAnchor.UpperCenter;
            layout.childControlHeight = false;
            layout.childControlWidth = false;
            layout.childForceExpandHeight = false;
            layout.childForceExpandWidth = false;

            Button reset = MakeButton(p, "Reset", "RESET DEFAULTS", new Vector2(-175f, -372f), new Vector2(320f, 66f), 18f);
            Button back = MakeButton(p, "Back", "BACK", new Vector2(175f, -372f), new Vector2(320f, 66f));

            // Шаблоны строк (неактивны, клонируются в Content)
            var templates = new GameObject("Templates", typeof(RectTransform));
            templates.transform.SetParent(p, false);
            templates.SetActive(false);
            GameObject choice = ChoiceRowTemplate(templates.transform);
            GameObject slider = SliderRowTemplate(templates.transform);
            GameObject info = InfoRowTemplate(templates.transform);
            GameObject key = KeyRowTemplate(templates.transform);

            var view = group.gameObject.AddComponent<SettingsView>();
            U.Set(view, "group", group);
            U.SetArray(view, "tabButtons", tabs);
            U.SetArray(view, "tabMarkers", markers);
            U.Set(view, "content", content);
            U.Set(view, "choiceTemplate", choice);
            U.Set(view, "sliderTemplate", slider);
            U.Set(view, "infoTemplate", info);
            U.Set(view, "keyTemplate", key);
            U.Set(view, "scroll", scroll);
            U.Set(view, "resetButton", reset);
            U.Set(view, "backButton", back);
            U.Set(view, "audioLibrary", U.Load<LastStand.Audio.AudioLibrary>($"{U.DataDir}/AudioLibrary.asset"));
            U.Set(view, "theme", Theme);
            return view;
        }

        private RectTransform RowBase(Transform parent, string name)
        {
            RectTransform row = Rect(name, parent, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(RowWidth, RowHeight));
            var bg = row.gameObject.AddComponent<Image>();
            bg.color = new Color(1f, 0.92f, 0.75f, 0.045f);
            bg.raycastTarget = false;
            var le = row.gameObject.AddComponent<LayoutElement>();
            le.preferredHeight = RowHeight;
            le.preferredWidth = RowWidth;
            TextMeshProUGUI label = Txt(row, "Label", "LABEL", titleFont, null, 19f, Theme.gold, TextAlignmentOptions.Left,
                new Vector2(-250f, 0f), new Vector2(440f, 40f), 4f);
            label.raycastTarget = false;
            return row;
        }

        private GameObject ChoiceRowTemplate(Transform parent)
        {
            RectTransform row = RowBase(parent, "ChoiceRow");
            MakeButton(row, "Prev", "<", new Vector2(110f, 0f), new Vector2(58f, 44f), 20f);
            Txt(row, "Value", "VALUE", boldFont, null, 18f, Theme.cream, TextAlignmentOptions.Center,
                new Vector2(275f, 0f), new Vector2(250f, 40f), 2f);
            MakeButton(row, "Next", ">", new Vector2(440f, 0f), new Vector2(58f, 44f), 20f);
            return row.gameObject;
        }

        private GameObject SliderRowTemplate(Transform parent)
        {
            RectTransform row = RowBase(parent, "SliderRow");
            Slider s = BuildSlider(row, new Vector2(255f, 0f), new Vector2(300f, 22f));
            s.name = "Slider";
            Txt(row, "Value", "100%", boldFont, null, 18f, Theme.cream, TextAlignmentOptions.Left,
                new Vector2(460f, 0f), new Vector2(80f, 40f), 1f);
            return row.gameObject;
        }

        private GameObject InfoRowTemplate(Transform parent)
        {
            RectTransform row = RowBase(parent, "InfoRow");
            Txt(row, "Value", "KEY", boldFont, null, 17f, Theme.cream, TextAlignmentOptions.Right,
                new Vector2(220f, 0f), new Vector2(500f, 40f), 2f);
            return row.gameObject;
        }

        /// <summary>Строка переназначения: кнопка с названием клавиши; клик — ждать новую клавишу.</summary>
        private GameObject KeyRowTemplate(Transform parent)
        {
            RectTransform row = RowBase(parent, "KeyRow");
            MakeButton(row, "Bind", "KEY", new Vector2(275f, 0f), new Vector2(330f, 44f), 18f);
            return row.gameObject;
        }

        /// <summary>Тонкая полоса прокрутки у правого края области строк.</summary>
        private static Scrollbar BuildScrollbar(RectTransform viewport)
        {
            RectTransform track = Rect("Scrollbar", viewport, new Vector2(1f, 0.5f), new Vector2(-6f, 0f), new Vector2(6f, 500f));
            var trackImg = track.gameObject.AddComponent<Image>();
            trackImg.color = new Color(1f, 0.92f, 0.75f, 0.06f);
            RectTransform area = Rect("Sliding Area", track, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            area.anchorMin = Vector2.zero;
            area.anchorMax = Vector2.one;
            RectTransform handle = Rect("Handle", area, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            handle.anchorMin = Vector2.zero;
            handle.anchorMax = Vector2.one;
            var handleImg = handle.gameObject.AddComponent<Image>();
            handleImg.color = new Color(0.86f, 0.7f, 0.42f, 0.75f);
            var bar = track.gameObject.AddComponent<Scrollbar>();
            bar.handleRect = handle;
            bar.targetGraphic = handleImg;
            bar.direction = Scrollbar.Direction.BottomToTop;
            return bar;
        }

        // ---------- Пауза ----------

        private void BuildPauseMenu(Transform root)
        {
            (RectTransform panel, CanvasGroup group) = Modal(root, "PauseMenu", "PAUSED", new Vector2(560f, 640f));
            Transform p = panel;
            Button resume = MakeButton(p, "Resume", "RESUME", new Vector2(0f, 110f), new Vector2(380f, 76f));
            Button settings = MakeButton(p, "Settings", "SETTINGS", new Vector2(0f, 20f), new Vector2(380f, 76f));
            Button menu = MakeButton(p, "MainMenu", "MAIN MENU", new Vector2(0f, -70f), new Vector2(380f, 76f));
            Button quit = MakeButton(p, "Quit", "QUIT GAME", new Vector2(0f, -160f), new Vector2(380f, 76f));
            Txt(p, "Hint", "ESC — RESUME", bodyFont, null, 14f, Theme.textMuted, TextAlignmentOptions.Center,
                new Vector2(0f, -250f), new Vector2(400f, 24f), 3f);

            SettingsView settingsView = BuildSettingsWindow(root);

            var holder = Rect("Pause", root, new Vector2(0.5f, 0.5f), Vector2.zero, Vector2.zero);
            var view = holder.gameObject.AddComponent<PauseMenuView>();
            U.Set(view, "group", group);
            U.Set(view, "settings", settingsView);
            U.Set(view, "resume", resume);
            U.Set(view, "settingsButton", settings);
            U.Set(view, "mainMenu", menu);
            U.Set(view, "quit", quit);
            U.Set(view, "audioLibrary", U.Load<LastStand.Audio.AudioLibrary>($"{U.DataDir}/AudioLibrary.asset"));
        }

        // ---------- Общие элементы ----------

        private void AddFpsCounter(Transform root)
        {
            TextMeshProUGUI fps = Txt(root, "FPS", "60 FPS", boldFont, null, 15f, Theme.goldLight, TextAlignmentOptions.Right,
                new Vector2(-24f, -18f), new Vector2(200f, 24f), 2f, new Vector2(1f, 1f));
            fps.rectTransform.pivot = new Vector2(1f, 1f);
            var view = fps.gameObject.AddComponent<FpsCounterView>();
            U.Set(view, "label", fps);
        }
    }
}
