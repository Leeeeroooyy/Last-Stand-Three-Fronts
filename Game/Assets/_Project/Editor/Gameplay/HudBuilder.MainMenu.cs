using LastStand.Heroes;
using LastStand.UI;
using TMPro;
using UnityEngine;
using UnityEngine.UI;
using U = LastStand.EditorTools.Gameplay.EditorAssetUtil;

namespace LastStand.EditorTools.Gameplay
{
    /// <summary>Префаб стартового меню: главная колонка, выбор героя, настройки, авторы, затемнение при переходах.</summary>
    public sealed partial class HudBuilder
    {
        public const string HeroRosterPath = U.DataDir + "/HeroRoster.asset";

        public GameObject MainMenuPrefab;

        private static readonly Vector2 LeftCenter = new Vector2(0f, 0.5f);

        private GameObject BuildMainMenu()
        {
            var go = new GameObject("MainMenu", typeof(RectTransform));
            go.layer = LayerMask.NameToLayer("UI");
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 10;
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            go.AddComponent<GraphicRaycaster>();
            go.AddComponent<UiScaleApplier>();
            Transform root = go.transform;
            var audioLib = U.Load<LastStand.Audio.AudioLibrary>($"{U.DataDir}/AudioLibrary.asset");

            // Затемнение слева под колонкой меню и золотая нить по краю.
            RectTransform shade = Stretch("Shade", root);
            shade.anchorMax = new Vector2(0.36f, 1f);
            var shadeImg = shade.gameObject.AddComponent<Image>();
            shadeImg.color = new Color(0.02f, 0.03f, 0.09f, 0.78f);
            shadeImg.raycastTarget = false;
            RectTransform edge = Rect("Edge", root, new Vector2(0.36f, 0.5f), Vector2.zero, new Vector2(2f, 0f));
            edge.anchorMin = new Vector2(0.36f, 0f);
            edge.anchorMax = new Vector2(0.36f, 1f);
            var edgeImg = edge.gameObject.AddComponent<Image>();
            edgeImg.color = new Color(Theme.goldDim.r, Theme.goldDim.g, Theme.goldDim.b, 0.8f);
            edgeImg.raycastTarget = false;

            // ---------- Главная колонка ----------
            RectTransform main = Rect("Main", root, LeftCenter, new Vector2(345f, 0f), new Vector2(620f, 1000f));
            var mainGroup = main.gameObject.AddComponent<CanvasGroup>();
            Img(main, "Crest", "crest.png", Theme.gold, new Vector2(0f, 360f), new Vector2(320f, 120f));
            Txt(main, "Title", "LAST STAND", titleFont, titleGlow, 82f, Theme.goldLight, TextAlignmentOptions.Center,
                new Vector2(0f, 248f), new Vector2(620f, 110f), 4f);
            Txt(main, "Subtitle", "THREE FRONTS", titleFont, null, 32f, Theme.gold, TextAlignmentOptions.Center,
                new Vector2(0f, 170f), new Vector2(620f, 44f), 40f);
            Img(main, "Divider", "divider.png", Color.white, new Vector2(0f, 122f), new Vector2(480f, 22f));

            Button play = MakeButton(main, "Play", "PLAY", new Vector2(0f, 30f), new Vector2(400f, 84f), 28f);
            Button settings = MakeButton(main, "Settings", "SETTINGS", new Vector2(0f, -70f), new Vector2(400f, 76f));
            Button credits = MakeButton(main, "Credits", "CREDITS", new Vector2(0f, -160f), new Vector2(400f, 76f));
            Button quit = MakeButton(main, "Quit", "QUIT", new Vector2(0f, -250f), new Vector2(400f, 76f));

            Txt(main, "Footer", "TEAM SPIRIT  ·  UNIVERSITY PROJECT  ·  2026", bodyFont, null, 14f, Theme.textMuted,
                TextAlignmentOptions.Center, new Vector2(0f, -440f), new Vector2(620f, 24f), 3f);

            // ---------- Выбор героя, настройки ----------
            HeroSelectView heroSelect = BuildHeroSelect(root, audioLib);
            SettingsView settingsView = BuildSettingsWindow(root);

            // ---------- Авторы ----------
            (RectTransform creditsPanel, CanvasGroup creditsGroup) = Modal(root, "CreditsPanel", "CREDITS", new Vector2(820f, 640f));
            Transform cp = creditsPanel;
            Txt(cp, "TeamTitle", "TEAM SPIRIT", titleFont, null, 22f, Theme.gold, TextAlignmentOptions.Center,
                new Vector2(0f, 150f), new Vector2(740f, 30f), 8f);
            var team = Txt(cp, "Team", "Vadim Zinovev  —  programming\nEvgenii Ponomarev  —  art\nAlexandro Papiashvili  —  game design",
                bodyFont, null, 18f, Theme.cream, TextAlignmentOptions.Center, new Vector2(0f, 88f), new Vector2(740f, 90f), 1f);
            team.lineSpacing = 12f;
            Img(cp, "Divider", "divider.png", Color.white, new Vector2(0f, 26f), new Vector2(420f, 20f));
            Txt(cp, "AssetsTitle", "ASSETS", titleFont, null, 22f, Theme.gold, TextAlignmentOptions.Center,
                new Vector2(0f, -10f), new Vector2(740f, 30f), 8f);
            var assets = Txt(cp, "Assets",
                "Characters — KayKit by Kay Lousberg  ·  Nature — Quaternius\nTowers & sounds — Kenney\n" +
                "Item icons — Lorc, Delapouite, Willdabeast, Zeromancer (game-icons.net, CC BY 3.0)\nFonts — TeX Gyre Pagella, Poppins",
                bodyFont, null, 16f, Theme.textMuted, TextAlignmentOptions.Center, new Vector2(0f, -88f), new Vector2(760f, 120f), 1f);
            assets.lineSpacing = 8f;
            Button creditsBack = MakeButton(cp, "Back", "BACK", new Vector2(0f, -228f), new Vector2(280f, 70f));

            // ---------- Загрузка и затемнение ----------
            TextMeshProUGUI loading = Txt(root, "Loading", "LOADING", titleFont, titleGlow, 26f, Theme.goldLight,
                TextAlignmentOptions.Right, new Vector2(-60f, 60f), new Vector2(500f, 40f), 10f, new Vector2(1f, 0f));
            loading.rectTransform.pivot = new Vector2(1f, 0f);
            RectTransform fadeRt = Stretch("Fade", root);
            var fadeImg = fadeRt.gameObject.AddComponent<Image>();
            fadeImg.color = new Color(0.01f, 0.01f, 0.03f, 1f);
            var fade = fadeRt.gameObject.AddComponent<CanvasGroup>();
            loading.transform.SetAsLastSibling();
            AddFpsCounter(root);

            var view = go.AddComponent<MainMenuView>();
            U.Set(view, "mainGroup", mainGroup);
            U.Set(view, "heroSelect", heroSelect);
            U.Set(view, "settingsView", settingsView);
            U.Set(view, "creditsGroup", creditsGroup);
            U.Set(view, "fade", fade);
            U.Set(view, "loadingText", loading);
            U.Set(view, "play", play);
            U.Set(view, "settings", settings);
            U.Set(view, "credits", credits);
            U.Set(view, "quit", quit);
            U.Set(view, "creditsBack", creditsBack);
            U.Set(view, "audioLibrary", audioLib);

            return U.SavePrefab(go, U.UiPrefabDir);
        }

        // ---------- Выбор героя ----------

        private HeroSelectView BuildHeroSelect(Transform root, LastStand.Audio.AudioLibrary audioLib)
        {
            RectTransform screen = Stretch("HeroSelect", root);
            var dim = screen.gameObject.AddComponent<Image>();
            dim.color = new Color(0.01f, 0.015f, 0.04f, 0.9f);
            var group = screen.gameObject.AddComponent<CanvasGroup>();

            Img(screen, "Crest", "crest.png", Theme.gold, new Vector2(0f, 455f), new Vector2(260f, 98f));
            Txt(screen, "Title", "CHOOSE YOUR HERO", titleFont, titleGlow, 50f, Theme.goldLight, TextAlignmentOptions.Center,
                new Vector2(0f, 375f), new Vector2(1200f, 70f), 12f);
            Img(screen, "Divider", "divider.png", Color.white, new Vector2(0f, 330f), new Vector2(560f, 22f));

            // Сетка карточек
            RectTransform grid = Rect("Grid", screen, new Vector2(0.5f, 0.5f), new Vector2(-455f, 10f), new Vector2(720f, 560f));
            var gl = grid.gameObject.AddComponent<GridLayoutGroup>();
            gl.cellSize = new Vector2(220f, 270f);
            gl.spacing = new Vector2(20f, 20f);
            gl.constraint = GridLayoutGroup.Constraint.FixedColumnCount;
            gl.constraintCount = 3;
            gl.childAlignment = TextAnchor.UpperCenter;
            GameObject card = HeroCardTemplate(screen);

            // Описание выбранного
            Image panel = Img(screen, "Details", "panel.png", Color.white, new Vector2(440f, 10f), new Vector2(800f, 600f), sliced: true);
            Transform d = panel.transform;
            Image frame = Img(d, "PortraitFrame", null, Theme.goldDim, new Vector2(-250f, 140f), new Vector2(212f, 264f));
            Image portrait = Img(frame.transform, "Portrait", null, Color.white, Vector2.zero, new Vector2(204f, 255f));
            portrait.preserveAspect = true;
            TextMeshProUGUI heroName = Txt(d, "Name", "AUREL", titleFont, titleGlow, 50f, Theme.goldLight, TextAlignmentOptions.Left,
                new Vector2(130f, 225f), new Vector2(480f, 64f), 8f);
            TextMeshProUGUI heroTitle = Txt(d, "HeroTitle", "the Sun Warden", nameFont, null, 24f, Theme.cream, TextAlignmentOptions.Left,
                new Vector2(130f, 178f), new Vector2(480f, 34f));
            heroTitle.fontStyle = FontStyles.Italic;
            Image tag = Img(d, "RoleTag", "tag.png", Color.white, new Vector2(-15f, 132f), new Vector2(170f, 36f), sliced: true);
            tag.rectTransform.pivot = new Vector2(0f, 0.5f);
            TextMeshProUGUI role = Txt(tag.transform, "Role", "CARRY", boldFont, null, 15f, Theme.goldLight,
                TextAlignmentOptions.Center, Vector2.zero, new Vector2(170f, 30f), 4f);
            TextMeshProUGUI lore = Txt(d, "Lore", "", bodyFont, null, 16f, Theme.cream, TextAlignmentOptions.TopLeft,
                new Vector2(130f, 50f), new Vector2(480f, 120f), 0.5f);
            lore.textWrappingMode = TextWrappingModes.Normal;
            HairLine(d, new Vector2(0f, 300f - 30f), 700f); // от нижнего края панели высотой 600
            TextMeshProUGUI stats = Txt(d, "Stats", "", boldFont, null, 14f, Theme.gold, TextAlignmentOptions.Center,
                new Vector2(0f, -58f), new Vector2(740f, 26f), 1f);

            var abilityButtons = new Button[4];
            for (int i = 0; i < 4; i++)
            {
                // Тот же слот, что в HUD матча: квадратная иконка в золотой рамке, клавиша на плашке.
                const float size = 86f;
                Image slot = Img(d, "Ability" + i, "ability_plate.png", new Color(0.07f, 0.06f, 0.05f, 1f),
                    new Vector2(-153f + i * 102f, -120f), new Vector2(size, size), raycast: true);
                Img(slot.transform, "Glow", "ability_halo.png", new Color(1f, 0.86f, 0.55f, 0f), Vector2.zero,
                    new Vector2(size * 1.45f, size * 1.45f));
                Image mask = Img(slot.transform, "IconMask", "ability_plate.png", Color.white, Vector2.zero, new Vector2(size, size));
                mask.gameObject.AddComponent<Mask>().showMaskGraphic = false;
                Image icon = Img(mask.transform, "Icon", null, Color.white, Vector2.zero, new Vector2(size * 0.86f, size * 0.86f));
                icon.preserveAspect = true;
                Image slotFrame = Img(slot.transform, "Frame", "ability_frame.png", Color.white, Vector2.zero, new Vector2(size, size));
                Image keyBadge = Img(slot.transform, "KeyBadge", "ability_key.png", Color.white,
                    new Vector2(-size * 0.5f + 11f, size * 0.5f - 7f), new Vector2(30f, 21f));
                Txt(keyBadge.transform, "Key", LastStand.Abilities.HeroAbilities.Hotkey(i), nameFont, null, 13.5f, Theme.goldLight,
                    TextAlignmentOptions.Center, new Vector2(0f, 0.5f), new Vector2(30f, 21f));

                var b = slot.gameObject.AddComponent<Button>();
                b.targetGraphic = slotFrame;
                ColorBlock cb = b.colors;
                cb.normalColor = new Color(0.82f, 0.8f, 0.78f, 1f);
                cb.highlightedColor = Color.white;
                cb.selectedColor = new Color(0.82f, 0.8f, 0.78f, 1f);
                cb.pressedColor = new Color(1f, 0.92f, 0.75f, 1f);
                cb.disabledColor = new Color(0.4f, 0.4f, 0.45f, 0.6f);
                cb.colorMultiplier = 1f;
                b.colors = cb;
                abilityButtons[i] = b;
            }
            TextMeshProUGUI abilityName = Txt(d, "AbilityName", "", titleFont, null, 20f, Theme.goldLight, TextAlignmentOptions.Center,
                new Vector2(0f, -200f), new Vector2(700f, 30f), 4f);
            TextMeshProUGUI abilityText = Txt(d, "AbilityText", "", bodyFont, null, 14f, Theme.textMuted, TextAlignmentOptions.Top,
                new Vector2(0f, -250f), new Vector2(680f, 70f), 0.5f);
            abilityText.textWrappingMode = TextWrappingModes.Normal;

            Button back = MakeButton(screen, "Back", "BACK", new Vector2(-200f, -430f), new Vector2(340f, 80f));
            Button lockIn = MakeButton(screen, "LockIn", "LOCK IN", new Vector2(200f, -430f), new Vector2(340f, 80f), 26f);

            var view = screen.gameObject.AddComponent<HeroSelectView>();
            U.Set(view, "group", group);
            U.Set(view, "roster", U.Load<HeroRoster>(HeroRosterPath));
            U.Set(view, "grid", grid);
            U.Set(view, "cardTemplate", card);
            U.Set(view, "lockedPortrait", U.UiSprite("portrait_shade.png"));
            U.Set(view, "portrait", portrait);
            U.Set(view, "heroName", heroName);
            U.Set(view, "heroTitle", heroTitle);
            U.Set(view, "roleTag", role);
            U.Set(view, "lore", lore);
            U.Set(view, "stats", stats);
            U.SetArray(view, "abilityButtons", abilityButtons);
            U.Set(view, "abilityName", abilityName);
            U.Set(view, "abilityText", abilityText);
            U.Set(view, "lockIn", lockIn);
            U.Set(view, "lockInLabel", lockIn.GetComponentInChildren<TextMeshProUGUI>());
            U.Set(view, "back", back);
            U.Set(view, "audioLibrary", audioLib);
            U.Set(view, "theme", Theme);
            return view;
        }

        /// <summary>Карточка героя в сетке: рамка, портрет, имя, роль.</summary>
        private GameObject HeroCardTemplate(Transform parent)
        {
            RectTransform card = Rect("HeroCard", parent, new Vector2(0.5f, 0.5f), Vector2.zero, new Vector2(220f, 270f));
            var bg = card.gameObject.AddComponent<Image>();
            bg.sprite = U.UiSprite("panel.png");
            bg.type = Image.Type.Sliced;
            bg.color = Color.white;
            var button = card.gameObject.AddComponent<Button>();
            ColorBlock cb = button.colors;
            cb.highlightedColor = new Color(1.2f, 1.12f, 0.95f, 1f);
            cb.colorMultiplier = 1.2f;
            button.colors = cb;
            // Портрет уже в золотой рамке; «Frame» — подложка-кайма, подсвечивает выбранного героя.
            Img(card, "Frame", null, new Color(0.55f, 0.5f, 0.42f, 1f), new Vector2(0f, 24f), new Vector2(180f, 224f));
            Image portrait = Img(card, "Portrait", null, Color.white, new Vector2(0f, 24f), new Vector2(172f, 215f));
            portrait.preserveAspect = true;
            Txt(card, "Name", "NAME", titleFont, null, 18f, Theme.goldLight, TextAlignmentOptions.Center,
                new Vector2(0f, -104f), new Vector2(200f, 26f), 4f);
            Txt(card, "Role", "ROLE", boldFont, null, 11f, Theme.textMuted, TextAlignmentOptions.Center,
                new Vector2(0f, -124f), new Vector2(210f, 18f), 2f);
            card.gameObject.SetActive(false);
            return card.gameObject;
        }

        /// <summary>Панель по центру экрана поверх затемнения, с заголовком и уголками ар-деко.</summary>
        private (RectTransform, CanvasGroup) Modal(Transform root, string name, string title, Vector2 size)
        {
            RectTransform dim = Stretch(name, root);
            var dimImg = dim.gameObject.AddComponent<Image>();
            dimImg.color = new Color(0.01f, 0.015f, 0.04f, 0.86f);
            dimImg.raycastTarget = true;
            var group = dim.gameObject.AddComponent<CanvasGroup>();
            Image panel = Img(dim, "Panel", "panel.png", Color.white, new Vector2(0f, 0f), size, sliced: true, raycast: true);
            Transform p = panel.transform;
            Img(p, "Crest", "crest.png", Theme.gold, new Vector2(0f, size.y * 0.5f - 18f), new Vector2(260f, 98f));
            Txt(p, "Title", title, titleFont, titleGlow, 54f, Theme.goldLight, TextAlignmentOptions.Center,
                new Vector2(0f, size.y * 0.5f - 105f), new Vector2(size.x - 60f, 70f), 12f);
            Vector2 half = size * 0.5f + new Vector2(16f, 16f);
            Corner(p, new Vector2(-half.x + 48f, half.y - 48f), new Vector3(1f, 1f, 1f));
            Corner(p, new Vector2(half.x - 48f, half.y - 48f), new Vector3(-1f, 1f, 1f));
            Corner(p, new Vector2(-half.x + 48f, -half.y + 48f), new Vector3(1f, -1f, 1f));
            Corner(p, new Vector2(half.x - 48f, -half.y + 48f), new Vector3(-1f, -1f, 1f));
            return (panel.rectTransform, group);
        }

        /// <summary>Ползунок в стиле полосок HUD: рамка, золотая заливка, ромб-ручка.</summary>
        private Slider BuildSlider(Transform parent, Vector2 pos, Vector2 size)
        {
            RectTransform rt = Rect("Volume", parent, new Vector2(0.5f, 0.5f), pos, size);
            var slider = rt.gameObject.AddComponent<Slider>();

            Image background = Img(rt, "Background", "thin_bar.png", Color.white, Vector2.zero, Vector2.zero, sliced: true, raycast: true);
            RectTransform bg = background.rectTransform;
            bg.anchorMin = Vector2.zero;
            bg.anchorMax = Vector2.one;
            bg.sizeDelta = Vector2.zero;

            RectTransform fillArea = Stretch("Fill Area", rt);
            fillArea.offsetMin = new Vector2(6f, 4f);
            fillArea.offsetMax = new Vector2(-6f, -4f);
            Image fill = Img(fillArea, "Fill", "thin_bar_fill.png", Theme.gold, Vector2.zero, Vector2.zero, sliced: true);
            fill.rectTransform.anchorMin = Vector2.zero;
            fill.rectTransform.anchorMax = new Vector2(0f, 1f);
            fill.rectTransform.sizeDelta = Vector2.zero;

            RectTransform handleArea = Stretch("Handle Slide Area", rt);
            handleArea.offsetMin = new Vector2(8f, 0f);
            handleArea.offsetMax = new Vector2(-8f, 0f);
            Image handle = Img(handleArea, "Handle", "diamond.png", Theme.goldLight, Vector2.zero, new Vector2(26f, 26f), raycast: true);
            handle.rectTransform.anchorMin = new Vector2(0f, 0.5f);
            handle.rectTransform.anchorMax = new Vector2(0f, 0.5f);

            slider.fillRect = fill.rectTransform;
            slider.handleRect = handle.rectTransform;
            slider.targetGraphic = handle;
            slider.direction = Slider.Direction.LeftToRight;
            slider.minValue = 0f;
            slider.maxValue = 1f;
            slider.value = 0.8f;
            var nav = slider.navigation;
            nav.mode = Navigation.Mode.None;
            slider.navigation = nav;
            return slider;
        }
    }
}
