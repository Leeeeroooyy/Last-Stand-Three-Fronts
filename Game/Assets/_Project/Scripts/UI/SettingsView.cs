using System;
using System.Collections.Generic;
using LastStand.Audio;
using LastStand.Core;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace LastStand.UI
{
    /// <summary>
    /// Окно настроек с вкладками. Строки собираются в коде из шаблонов (выбор «‹ значение ›», ползунок, справка),
    /// поэтому новая настройка — это одна строчка в BuildTab. Изменения применяются сразу и сохраняются.
    /// Одно и то же окно используется в стартовом меню и в меню паузы.
    /// </summary>
    public sealed class SettingsView : MonoBehaviour
    {
        private static readonly string[] TabNames = { "GRAPHICS", "AUDIO", "GAMEPLAY", "INTERFACE", "CONTROLS" };

        [SerializeField] private CanvasGroup group;
        [SerializeField] private Button[] tabButtons;
        [SerializeField] private Image[] tabMarkers;
        [SerializeField] private RectTransform content;
        [SerializeField] private GameObject choiceTemplate;
        [SerializeField] private GameObject sliderTemplate;
        [SerializeField] private GameObject infoTemplate;
        [SerializeField] private Button resetButton;
        [SerializeField] private Button backButton;
        [SerializeField] private AudioLibrary audioLibrary;
        [SerializeField] private UiTheme theme;

        private readonly List<Action> refreshers = new List<Action>();
        private int tab;
        private bool built;

        public CanvasGroup Group => group;
        public Button BackButton => backButton;

        private void Awake()
        {
            for (int i = 0; i < tabButtons.Length; i++)
            {
                int index = i;
                tabButtons[i].onClick.AddListener(() =>
                {
                    Click();
                    ShowTab(index);
                });
            }
            resetButton.onClick.AddListener(() =>
            {
                Click();
                GameSettings.ResetToDefaults();
                ShowTab(tab);
            });
        }

        private void OnEnable()
        {
            GameSettings.Changed += Refresh;
            if (!built) ShowTab(0);
            else Refresh();
        }

        private void OnDisable()
        {
            GameSettings.Changed -= Refresh;
            GameSettings.Save();
        }

        // ---------- Вкладки ----------

        private void ShowTab(int index)
        {
            built = true;
            tab = index;
            for (int i = 0; i < tabMarkers.Length; i++)
            {
                tabMarkers[i].enabled = i == index;
                var label = tabButtons[i].GetComponentInChildren<TMP_Text>();
                if (label != null && theme != null) label.color = i == index ? theme.goldLight : theme.textMuted;
            }

            for (int i = content.childCount - 1; i >= 0; i--)
                Destroy(content.GetChild(i).gameObject);
            refreshers.Clear();
            BuildTab(index);
            Refresh();
        }

        private void BuildTab(int index)
        {
            switch (index)
            {
                case 0:
                    Choice("DISPLAY MODE", () => GameSettings.Display.ToString().ToUpperInvariant(),
                        d => GameSettings.Display = (GameSettings.DisplayMode)Wrap((int)GameSettings.Display + d, 3));
                    Choice("RESOLUTION", () => $"{GameSettings.Resolution.x} × {GameSettings.Resolution.y}", d =>
                    {
                        List<Vector2Int> list = GameSettings.Resolutions;
                        int i = Mathf.Max(0, list.IndexOf(GameSettings.Resolution));
                        GameSettings.Resolution = list[Wrap(i + d, list.Count)];
                    });
                    Choice("QUALITY PRESET", () => GameSettings.QualityName.ToUpperInvariant(), d => GameSettings.Quality += d);
                    Choice("V-SYNC", () => OnOff(GameSettings.VSync), _ => GameSettings.VSync = !GameSettings.VSync);
                    Choice("FRAME LIMIT", () => GameSettings.VSync ? "V-SYNC"
                            : GameSettings.FrameLimits[GameSettings.FrameLimit] > 0 ? $"{GameSettings.FrameLimits[GameSettings.FrameLimit]} FPS" : "UNLIMITED",
                        d => GameSettings.FrameLimit = Wrap(GameSettings.FrameLimit + d, GameSettings.FrameLimits.Length));
                    Slider("RENDER SCALE", 0.5f, 1f, () => GameSettings.RenderScale, v => GameSettings.RenderScale = v, Percent);
                    Choice("ANTI-ALIASING", () => GameSettings.AntiAliasing == 0 ? "OFF" : $"MSAA {GameSettings.MsaaLevels[GameSettings.AntiAliasing]}×",
                        d => GameSettings.AntiAliasing = Wrap(GameSettings.AntiAliasing + d, GameSettings.MsaaLevels.Length));
                    Choice("SHADOWS", () => GameSettings.ShadowNames[GameSettings.Shadows],
                        d => GameSettings.Shadows = Wrap(GameSettings.Shadows + d, GameSettings.ShadowNames.Length));
                    break;

                case 1:
                    Slider("MASTER VOLUME", 0f, 1f, () => GameSettings.MasterVolume, v => GameSettings.MasterVolume = v, Percent);
                    Slider("EFFECTS", 0f, 1f, () => GameSettings.EffectsVolume, v => GameSettings.EffectsVolume = v, Percent);
                    Slider("INTERFACE", 0f, 1f, () => GameSettings.InterfaceVolume, v => GameSettings.InterfaceVolume = v, Percent);
                    break;

                case 2:
                    Choice("AUTO ATTACK", () => OnOff(GameSettings.AutoAttack), _ => GameSettings.AutoAttack = !GameSettings.AutoAttack);
                    Choice("QUICK CAST", () => OnOff(GameSettings.QuickCast), _ => GameSettings.QuickCast = !GameSettings.QuickCast);
                    Choice("EDGE PAN", () => OnOff(GameSettings.EdgePan), _ => GameSettings.EdgePan = !GameSettings.EdgePan);
                    Slider("CAMERA SPEED", 0.4f, 2f, () => GameSettings.CameraSpeed, v => GameSettings.CameraSpeed = v, v => $"{v:0.0}×");
                    break;

                case 3:
                    Slider("UI SCALE", 0.8f, 1.25f, () => GameSettings.UiScale, v => GameSettings.UiScale = v, Percent);
                    Choice("SHOW FPS", () => OnOff(GameSettings.ShowFps), _ => GameSettings.ShowFps = !GameSettings.ShowFps);
                    break;

                default:
                    Info("MOVE / ATTACK", "RIGHT CLICK");
                    Info("ABILITIES", "Q  W  E  R");
                    Info("CONFIRM / CANCEL TARGET", "LEFT CLICK  /  RIGHT CLICK");
                    Info("ATTACK MOVE", "A + LEFT CLICK");
                    Info("STOP  /  HOLD POSITION", "S  /  H");
                    Info("CENTER CAMERA ON HERO", "SPACE");
                    Info("MOVE CAMERA", "ARROWS  ·  SCREEN EDGE  ·  MIDDLE MOUSE");
                    Info("ZOOM", "MOUSE WHEEL");
                    Info("PAUSE MENU", "ESC");
                    break;
            }
        }

        private void Refresh()
        {
            foreach (Action r in refreshers) r();
        }

        // ---------- Строки ----------

        private void Choice(string label, Func<string> value, Action<int> step)
        {
            GameObject row = Row(choiceTemplate, label);
            var valueText = Find<TMP_Text>(row, "Value");
            Find<Button>(row, "Prev").onClick.AddListener(() => { step(-1); Click(); });
            Find<Button>(row, "Next").onClick.AddListener(() => { step(+1); Click(); });
            refreshers.Add(() => valueText.SetText(value()));
        }

        private void Slider(string label, float min, float max, Func<float> get, Action<float> set, Func<float, string> format)
        {
            GameObject row = Row(sliderTemplate, label);
            var slider = Find<UnityEngine.UI.Slider>(row, "Slider");
            var valueText = Find<TMP_Text>(row, "Value");
            slider.minValue = min;
            slider.maxValue = max;
            slider.SetValueWithoutNotify(get());
            slider.onValueChanged.AddListener(v => set(v));
            refreshers.Add(() =>
            {
                slider.SetValueWithoutNotify(get());
                valueText.SetText(format(get()));
            });
        }

        private void Info(string label, string value)
        {
            GameObject row = Row(infoTemplate, label);
            Find<TMP_Text>(row, "Value").SetText(value);
        }

        private GameObject Row(GameObject template, string label)
        {
            GameObject row = Instantiate(template, content);
            row.name = label;
            row.SetActive(true);
            Find<TMP_Text>(row, "Label").SetText(label);
            return row;
        }

        private static T Find<T>(GameObject row, string child) where T : Component
        {
            Transform t = row.transform.Find(child);
            return t != null ? t.GetComponent<T>() : null;
        }

        private static int Wrap(int v, int n) => (v % n + n) % n;
        private static string OnOff(bool v) => v ? "ON" : "OFF";
        private static string Percent(float v) => $"{v * 100f:0}%";

        private void Click()
        {
            if (audioLibrary != null)
                GameAudio.Play2D(audioLibrary.uiClick, 0.6f);
        }
    }
}
