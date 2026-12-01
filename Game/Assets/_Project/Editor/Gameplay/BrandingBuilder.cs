using UnityEditor;
using UnityEditor.Build;
using UnityEngine;
using U = LastStand.EditorTools.Gameplay.EditorAssetUtil;

namespace LastStand.EditorTools.Gameplay
{
    /// <summary>
    /// Оформление сборки: название игры, иконка приложения и заставка при запуске.
    /// Герб (Art/Branding/emblem.png) сделан из LogoConcept/Logo.jpg: шестиугольник на пергаменте, прозрачный фон.
    /// </summary>
    public static class BrandingBuilder
    {
        public const string EmblemPath = U.Root + "/Art/Branding/emblem.png";
        public const string ProductName = "Last Stand: Three Fronts";

        private static readonly Color SplashBackground = new Color(0.035f, 0.04f, 0.075f);

        [MenuItem("Last Stand/Build/Apply Branding (icon, splash, name)")]
        public static void Apply()
        {
            EnsureEmblemImport();
            var icon = AssetDatabase.LoadAssetAtPath<Texture2D>(EmblemPath);
            var sprite = AssetDatabase.LoadAssetAtPath<Sprite>(EmblemPath);
            if (icon == null || sprite == null)
            {
                Debug.LogError($"[Last Stand] Нет герба {EmblemPath} — иконка и заставка не настроены.");
                return;
            }

            PlayerSettings.productName = ProductName;

            // Иконка по умолчанию: Unity сама нарежет все размеры для Windows/macOS/Linux.
            PlayerSettings.SetIcons(NamedBuildTarget.Unknown, new[] { icon }, IconKind.Any);

            // Заставка: герб на тёмном фоне, без логотипа Unity (в Unity 6 он необязателен).
            PlayerSettings.SplashScreen.show = true;
            PlayerSettings.SplashScreen.showUnityLogo = false;
            PlayerSettings.SplashScreen.drawMode = PlayerSettings.SplashScreen.DrawMode.AllSequential;
            PlayerSettings.SplashScreen.animationMode = PlayerSettings.SplashScreen.AnimationMode.Dolly;
            PlayerSettings.SplashScreen.backgroundColor = SplashBackground;
            PlayerSettings.SplashScreen.overlayOpacity = 0f;
            PlayerSettings.SplashScreen.blurBackgroundImage = false;
            PlayerSettings.SplashScreen.logos = new[] { PlayerSettings.SplashScreenLogo.Create(2f, sprite) };

            AssetDatabase.SaveAssets();
            Debug.Log($"[Last Stand] Оформление сборки: «{ProductName}», иконка и заставка из {EmblemPath}.");
        }

        /// <summary>Герб импортируется как спрайт с прозрачностью (нужен и иконке, и заставке, и экрану загрузки).</summary>
        public static void EnsureEmblemImport()
        {
            if (!(AssetImporter.GetAtPath(EmblemPath) is TextureImporter ti))
                return;
            bool dirty = ti.textureType != TextureImporterType.Sprite || ti.spriteImportMode != SpriteImportMode.Single ||
                         !ti.alphaIsTransparency || ti.maxTextureSize != 1024 || ti.mipmapEnabled;
            if (!dirty)
                return;
            ti.textureType = TextureImporterType.Sprite;
            ti.spriteImportMode = SpriteImportMode.Single;
            ti.alphaIsTransparency = true;
            ti.mipmapEnabled = false;
            ti.maxTextureSize = 1024;
            ti.textureCompression = TextureImporterCompression.CompressedHQ;
            ti.SaveAndReimport();
        }
    }
}
