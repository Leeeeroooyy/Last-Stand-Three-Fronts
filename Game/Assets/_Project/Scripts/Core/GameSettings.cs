using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using UnityEngine.SceneManagement;

namespace LastStand.Core
{
    /// <summary>
    /// Настройки игрока: графика, звук, управление, интерфейс. Хранятся в PlayerPrefs, применяются сразу.
    /// Графика URP меняется в активном ассете конвейера; в редакторе исходные значения восстанавливаются
    /// при выходе из Play Mode, чтобы настройки игрока не попадали в файлы проекта.
    /// </summary>
    public static class GameSettings
    {
        public enum DisplayMode { Fullscreen = 0, Borderless = 1, Windowed = 2 }

        public static readonly int[] FrameLimits = { 30, 60, 120, 144, 0 };
        /// <summary>Сглаживание — только пост-обработкой на камере (MSAA выключен: на фоне SMAA почти незаметен и дорог).</summary>
        public enum AaMode { Off = 0, Fxaa = 1, Smaa = 2, Taa = 3 }
        public static readonly string[] AaNames = { "OFF", "FXAA", "SMAA", "TAA" };
        public static readonly string[] ShadowNames = { "OFF", "LOW", "MEDIUM", "HIGH" };
        // Камера на максимальном отдалении видит землю примерно на 90 м — тени должны доходить до края экрана.
        private static readonly float[] ShadowDistances = { 0f, 60f, 100f, 140f };
        private static readonly int[] ShadowResolutions = { 512, 1024, 2048, 4096 };

        /// <summary>Любая настройка изменилась (UI-масштаб, счётчик FPS и т.п. подписываются).</summary>
        public static event Action Changed;

        // =====================================================================
        // Хранилище

        private const string Prefix = "ls.";

        private static float GetF(string key, float def) => PlayerPrefs.GetFloat(Prefix + key, def);
        private static int GetI(string key, int def) => PlayerPrefs.GetInt(Prefix + key, def);
        private static bool GetB(string key, bool def) => PlayerPrefs.GetInt(Prefix + key, def ? 1 : 0) != 0;

        private static void Set(string key, float v) { PlayerPrefs.SetFloat(Prefix + key, v); Changed?.Invoke(); }
        private static void Set(string key, int v) { PlayerPrefs.SetInt(Prefix + key, v); Changed?.Invoke(); }
        private static void Set(string key, bool v) => Set(key, v ? 1 : 0);

        public static void Save() => PlayerPrefs.Save();

        /// <summary>Для настроек, которые хранятся вне этого класса (переназначение клавиш).</summary>
        internal static void NotifyChanged() => Changed?.Invoke();

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Changed = null;
            originals.Clear();
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void ApplyAll()
        {
            if (PlayerPrefs.HasKey(Prefix + "quality"))
                QualitySettings.SetQualityLevel(Mathf.Clamp(GetI("quality", 0), 0, QualitySettings.names.Length - 1), true);
            AudioListener.volume = MasterVolume;
            ApplyFrameRate();
            ApplyPipeline();
            SceneManager.sceneLoaded -= OnSceneLoaded;
            SceneManager.sceneLoaded += OnSceneLoaded;
#if UNITY_EDITOR
            Application.quitting += RestorePipeline;
#endif
        }

        /// <summary>Сброс всех настроек к значениям по умолчанию.</summary>
        public static void ResetToDefaults()
        {
            foreach (string key in new[]
                     {
                         "quality", "vsync", "fps", "scale", "aa", "msaa", "shadows", "master", "effects", "ui",
                         "autoattack", "quickcast", "edgepan", "camspeed", "uiscale", "showfps"
                     })
                PlayerPrefs.DeleteKey(Prefix + key);
            KeyBindings.ResetAll();
            AudioListener.volume = MasterVolume;
            ApplyFrameRate();
            ApplyPipeline();
            ApplyCameraAntiAliasing();
            Changed?.Invoke();
        }

        // =====================================================================
        // Графика

        public static DisplayMode Display
        {
            get => Screen.fullScreenMode switch
            {
                FullScreenMode.ExclusiveFullScreen => DisplayMode.Fullscreen,
                FullScreenMode.FullScreenWindow => DisplayMode.Borderless,
                _ => DisplayMode.Windowed
            };
            set
            {
                Screen.fullScreenMode = value switch
                {
                    DisplayMode.Fullscreen => FullScreenMode.ExclusiveFullScreen,
                    DisplayMode.Borderless => FullScreenMode.FullScreenWindow,
                    _ => FullScreenMode.Windowed
                };
                Changed?.Invoke();
            }
        }

        /// <summary>Доступные разрешения без повторов по частоте обновления.</summary>
        public static List<Vector2Int> Resolutions
        {
            get
            {
                var list = new List<Vector2Int>();
                foreach (Resolution r in Screen.resolutions)
                {
                    var v = new Vector2Int(r.width, r.height);
                    if (!list.Contains(v)) list.Add(v);
                }
                var current = new Vector2Int(Screen.width, Screen.height);
                if (!list.Contains(current)) list.Add(current);
                list.Sort((a, b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y));
                return list;
            }
        }

        public static Vector2Int Resolution
        {
            get => new Vector2Int(Screen.width, Screen.height);
            set
            {
                Screen.SetResolution(value.x, value.y, Screen.fullScreenMode);
                Changed?.Invoke();
            }
        }

        public static int Quality
        {
            get => QualitySettings.GetQualityLevel();
            set
            {
                int n = QualitySettings.names.Length;
                int level = (value % n + n) % n;
                QualitySettings.SetQualityLevel(level, true);
                PlayerPrefs.SetInt(Prefix + "quality", level);
                ApplyFrameRate();
                ApplyPipeline();
                Changed?.Invoke();
            }
        }

        public static string QualityName => QualitySettings.names[Quality];

        public static bool VSync
        {
            get => GetB("vsync", true);
            set { Set("vsync", value); ApplyFrameRate(); }
        }

        /// <summary>Индекс в FrameLimits (последний — без ограничения).</summary>
        public static int FrameLimit
        {
            get => Mathf.Clamp(GetI("fps", 1), 0, FrameLimits.Length - 1);
            set { Set("fps", Mathf.Clamp(value, 0, FrameLimits.Length - 1)); ApplyFrameRate(); }
        }

        public static float RenderScale
        {
            get => GetF("scale", 1f);
            set { Set("scale", Mathf.Clamp(value, 0.5f, 1f)); ApplyPipeline(); }
        }

        public static AaMode AntiAliasing
        {
            get => (AaMode)Mathf.Clamp(GetI("aa", (int)AaMode.Smaa), 0, AaNames.Length - 1);
            set { Set("aa", Mathf.Clamp((int)value, 0, AaNames.Length - 1)); ApplyCameraAntiAliasing(); }
        }

        /// <summary>Индекс в ShadowNames (0 — без теней).</summary>
        public static int Shadows
        {
            get => Mathf.Clamp(GetI("shadows", 2), 0, ShadowNames.Length - 1);
            set { Set("shadows", Mathf.Clamp(value, 0, ShadowNames.Length - 1)); ApplyPipeline(); }
        }

        private static void ApplyFrameRate()
        {
            QualitySettings.vSyncCount = VSync ? 1 : 0;
            Application.targetFrameRate = VSync ? -1 : (FrameLimits[FrameLimit] > 0 ? FrameLimits[FrameLimit] : -1);
        }

        // ---------- URP ----------

        private struct PipelineValues
        {
            public float Scale, Distance;
            public int Msaa, Resolution;
        }

        private static readonly Dictionary<UniversalRenderPipelineAsset, PipelineValues> originals =
            new Dictionary<UniversalRenderPipelineAsset, PipelineValues>();

        private static UniversalRenderPipelineAsset ActivePipeline =>
            (QualitySettings.renderPipeline ?? GraphicsSettings.defaultRenderPipeline) as UniversalRenderPipelineAsset;

        private static void ApplyPipeline()
        {
            UniversalRenderPipelineAsset urp = ActivePipeline;
            if (urp == null)
                return;
            if (!originals.ContainsKey(urp))
                originals[urp] = new PipelineValues
                {
                    Scale = urp.renderScale, Distance = urp.shadowDistance,
                    Msaa = urp.msaaSampleCount, Resolution = urp.mainLightShadowmapResolution
                };
            urp.renderScale = RenderScale;
            urp.msaaSampleCount = 1;
            urp.shadowDistance = ShadowDistances[Shadows];
            urp.mainLightShadowmapResolution = ShadowResolutions[Mathf.Max(0, Shadows)];
        }

        /// <summary>
        /// Режим сглаживания основной камеры. Камеры без пост-обработки (миникарта, меню) не трогаем.
        /// Вызывается при загрузке сцены и при смене настройки.
        /// </summary>
        private static void OnSceneLoaded(Scene scene, LoadSceneMode mode) => ApplyCameraAntiAliasing();

        public static void ApplyCameraAntiAliasing()
        {
            Camera cam = Camera.main;
            if (cam == null || !cam.TryGetComponent(out UniversalAdditionalCameraData data) || !data.renderPostProcessing)
                return;
            switch (AntiAliasing)
            {
                case AaMode.Fxaa:
                    data.antialiasing = AntialiasingMode.FastApproximateAntialiasing;
                    break;
                case AaMode.Smaa:
                    data.antialiasing = AntialiasingMode.SubpixelMorphologicalAntiAliasing;
                    data.antialiasingQuality = AntialiasingQuality.Medium;
                    break;
                case AaMode.Taa:
                    data.antialiasing = AntialiasingMode.TemporalAntiAliasing;
                    ref TemporalAA.Settings taa = ref data.taaSettings;
                    taa.quality = TemporalAAQuality.High;
                    taa.contrastAdaptiveSharpening = 0.35f; // возвращает чёткость, которую съедает накопление кадров
                    data.resetHistory = true;
                    break;
                default:
                    data.antialiasing = AntialiasingMode.None;
                    break;
            }
        }

#if UNITY_EDITOR
        private static void RestorePipeline()
        {
            foreach (var pair in originals)
            {
                if (pair.Key == null) continue;
                pair.Key.renderScale = pair.Value.Scale;
                pair.Key.shadowDistance = pair.Value.Distance;
                pair.Key.msaaSampleCount = pair.Value.Msaa;
                pair.Key.mainLightShadowmapResolution = pair.Value.Resolution;
            }
            originals.Clear();
        }
#endif

        // =====================================================================
        // Звук

        public static float MasterVolume
        {
            get => GetF("master", 0.8f);
            set
            {
                Set("master", Mathf.Clamp01(value));
                AudioListener.volume = MasterVolume;
            }
        }

        public static float EffectsVolume
        {
            get => GetF("effects", 1f);
            set => Set("effects", Mathf.Clamp01(value));
        }

        public static float InterfaceVolume
        {
            get => GetF("ui", 0.8f);
            set => Set("ui", Mathf.Clamp01(value));
        }

        // =====================================================================
        // Управление

        /// <summary>Герой сам атакует врагов поблизости, когда стоит без приказа.</summary>
        public static bool AutoAttack
        {
            get => GetB("autoattack", true);
            set => Set("autoattack", value);
        }

        /// <summary>Способности применяются сразу по нажатию клавиши — в точку под курсором.</summary>
        public static bool QuickCast
        {
            get => GetB("quickcast", false);
            set => Set("quickcast", value);
        }

        public static bool EdgePan
        {
            get => GetB("edgepan", true);
            set => Set("edgepan", value);
        }

        public static float CameraSpeed
        {
            get => GetF("camspeed", 1f);
            set => Set("camspeed", Mathf.Clamp(value, 0.4f, 2f));
        }

        // =====================================================================
        // Интерфейс

        public static float UiScale
        {
            get => GetF("uiscale", 1f);
            set => Set("uiscale", Mathf.Clamp(value, 0.8f, 1.25f));
        }

        public static bool ShowFps
        {
            get => GetB("showfps", false);
            set => Set("showfps", value);
        }
    }
}
