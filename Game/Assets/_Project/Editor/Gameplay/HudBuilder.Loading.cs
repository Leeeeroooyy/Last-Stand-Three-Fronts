using LastStand.UI;
using TMPro;
using UnityEditor;
using UnityEngine;
using UnityEngine.UI;
using U = LastStand.EditorTools.Gameplay.EditorAssetUtil;

namespace LastStand.EditorTools.Gameplay
{
    /// <summary>Экран загрузки: префаб в Resources (его создаёт LoadingScreen.Load в любой сцене).</summary>
    public sealed partial class HudBuilder
    {
        public const string LoadingDir = U.Root + "/Resources";
        public GameObject LoadingPrefab;

        private GameObject BuildLoadingScreen()
        {
            var go = new GameObject("LoadingScreen", typeof(RectTransform));
            go.layer = LayerMask.NameToLayer("UI");
            var canvas = go.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            canvas.sortingOrder = 1000; // поверх меню, HUD и стартового баннера
            var scaler = go.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;
            go.AddComponent<GraphicRaycaster>(); // блокирует клики по сцене под экраном
            var group = go.AddComponent<CanvasGroup>();
            Transform root = go.transform;

            // Фон: обзор карты, затемнённый и чуть увеличенный (дрейфует в LoadingScreen.Update).
            RectTransform bgRt = Stretch("Background", root);
            var bg = bgRt.gameObject.AddComponent<RawImage>();
            bg.texture = AssetDatabase.LoadAssetAtPath<Texture2D>(U.Root + "/Art/Generated/Map_Overview.png");
            bg.color = bg.texture != null ? new Color(0.34f, 0.32f, 0.38f, 1f) : new Color(0.03f, 0.035f, 0.07f, 1f);
            bg.uvRect = new Rect(0.2f, 0.33f, 0.6f, 0.6f * 1080f / 1920f); // квадратная карта без растяжения на 16:9
            bg.raycastTarget = true;
            Image shade = Stretch("Shade", root).gameObject.AddComponent<Image>();
            shade.color = new Color(0.02f, 0.025f, 0.06f, 0.5f);
            shade.raycastTarget = false;

            // Центр: герб, название, заголовок загрузки.
            var emblemSprite = AssetDatabase.LoadAssetAtPath<Sprite>(BrandingBuilder.EmblemPath);
            Image emblem = Img(root, "Emblem", null, Color.white, new Vector2(0f, 230f), new Vector2(230f, 230f));
            emblem.sprite = emblemSprite;
            emblem.preserveAspect = true;
            emblem.enabled = emblemSprite != null;
            Txt(root, "Title", "LAST STAND", titleFont, titleGlow, 78f, Theme.goldLight, TextAlignmentOptions.Center,
                new Vector2(0f, 58f), new Vector2(900f, 100f), 4f);
            Txt(root, "Subtitle", "THREE FRONTS", titleFont, null, 28f, Theme.gold, TextAlignmentOptions.Center,
                new Vector2(0f, -12f), new Vector2(900f, 40f), 40f);
            Img(root, "Divider", "divider.png", Color.white, new Vector2(0f, -56f), new Vector2(480f, 22f));
            TextMeshProUGUI heading = Txt(root, "Heading", "THE FRONTS ARE FORMING", bodyFont, bodyShadow, 17f, Theme.cream,
                TextAlignmentOptions.Center, new Vector2(0f, -100f), new Vector2(900f, 28f), 8f);

            // Нижняя полоса: герой, совет, прогресс.
            RectTransform strip = Rect("Strip", root, new Vector2(0.5f, 0f), new Vector2(0f, 120f), new Vector2(0f, 240f));
            strip.anchorMin = new Vector2(0f, 0f);
            strip.anchorMax = new Vector2(1f, 0f);
            var stripImg = strip.gameObject.AddComponent<Image>();
            stripImg.color = new Color(0.012f, 0.016f, 0.04f, 0.88f);
            stripImg.raycastTarget = false;
            RectTransform edge = Rect("Edge", strip, new Vector2(0.5f, 1f), Vector2.zero, new Vector2(0f, 2f));
            edge.anchorMin = new Vector2(0f, 1f);
            edge.anchorMax = new Vector2(1f, 1f);
            var edgeImg = edge.gameObject.AddComponent<Image>();
            edgeImg.color = new Color(Theme.goldDim.r, Theme.goldDim.g, Theme.goldDim.b, 0.9f);
            edgeImg.raycastTarget = false;

            RectTransform hero = Rect("Hero", strip, new Vector2(0f, 0.5f), new Vector2(110f, 22f), new Vector2(560f, 170f), new Vector2(0f, 0.5f));
            // Рамка — золотая подложка на 3 px шире портрета.
            Image portraitFrame = Img(hero, "PortraitFrame", null, Theme.goldDim, new Vector2(-205f, 0f), new Vector2(134f, 166f));
            Image portrait = Img(portraitFrame.transform, "Portrait", null, Color.white, Vector2.zero, new Vector2(128f, 160f));
            Txt(hero, "Caption", "YOUR HERO", bodyFont, null, 14f, Theme.textMuted, TextAlignmentOptions.Left,
                new Vector2(110f, 44f), new Vector2(380f, 22f), 6f);
            TextMeshProUGUI heroName = Txt(hero, "Name", "HERO", titleFont, null, 42f, Theme.goldLight, TextAlignmentOptions.Left,
                new Vector2(110f, 6f), new Vector2(380f, 54f), 3f);
            TextMeshProUGUI heroTitle = Txt(hero, "HeroTitle", "", bodyFont, null, 16f, Theme.cream, TextAlignmentOptions.Left,
                new Vector2(110f, -34f), new Vector2(380f, 24f), 4f);

            RectTransform tipBox = Rect("Tip", strip, new Vector2(1f, 0.5f), new Vector2(-110f, 30f), new Vector2(820f, 120f), new Vector2(1f, 0.5f));
            Txt(tipBox, "Caption", "TIP", titleFont, null, 18f, Theme.gold, TextAlignmentOptions.Left,
                new Vector2(30f, 38f), new Vector2(760f, 26f), 10f);
            TextMeshProUGUI tip = Txt(tipBox, "Text", "", bodyFont, null, 18f, Theme.cream, TextAlignmentOptions.TopLeft,
                new Vector2(30f, -14f), new Vector2(760f, 70f), 0.5f);
            tip.textWrappingMode = TextWrappingModes.Normal;

            RectTransform track = Rect("Bar", strip, new Vector2(0.5f, 0f), new Vector2(0f, 34f), new Vector2(-220f, 6f));
            track.anchorMin = new Vector2(0f, 0f);
            track.anchorMax = new Vector2(1f, 0f);
            var trackImg = track.gameObject.AddComponent<Image>();
            trackImg.color = new Color(1f, 0.92f, 0.75f, 0.1f);
            trackImg.raycastTarget = false;
            RectTransform fill = Rect("Fill", track, Vector2.zero, Vector2.zero, Vector2.zero, Vector2.zero);
            fill.anchorMin = Vector2.zero;
            fill.anchorMax = new Vector2(0f, 1f);
            var fillImg = fill.gameObject.AddComponent<Image>();
            fillImg.color = Theme.gold;
            fillImg.raycastTarget = false;
            TextMeshProUGUI percent = Txt(strip, "Percent", "LOADING  0%", boldFont, null, 15f, Theme.goldLight, TextAlignmentOptions.Right,
                new Vector2(-110f, 58f), new Vector2(300f, 24f), 4f, new Vector2(1f, 0f));
            percent.rectTransform.pivot = new Vector2(1f, 0.5f);

            var view = go.AddComponent<LoadingScreen>();
            U.Set(view, "group", group);
            U.Set(view, "background", bg);
            U.Set(view, "heroBlock", hero.gameObject);
            U.Set(view, "portrait", portrait);
            U.Set(view, "heroName", heroName);
            U.Set(view, "heroTitle", heroTitle);
            U.Set(view, "heading", heading);
            U.Set(view, "tip", tip);
            U.Set(view, "barFill", fill);
            U.Set(view, "percent", percent);
            return U.SavePrefab(go, LoadingDir);
        }
    }
}
