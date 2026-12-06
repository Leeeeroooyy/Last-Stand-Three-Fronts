using System;
using System.Collections.Generic;
using LastStand.Audio;
using LastStand.Core;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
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
        [SerializeField] private GameObject keyTemplate;
        [SerializeField] private ScrollRect scroll;
        [SerializeField] private Button resetButton;
        [SerializeField] private Button backButton;
        [SerializeField] private AudioLibrary audioLibrary;
        [SerializeField] private UiTheme theme;

        private readonly List<Action> refreshers = new List<Action>();
        private int tab;
        private bool built;
        private GameAction? capturing;
        private int captureFrame;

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
            StopCapture();
            GameSettings.Changed -= Refresh;
            GameSettings.Save();
        }

        // ---------- Вкладки ----------

        private void ShowTab(int index)
        {
            StopCapture();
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
            if (scroll != null)
                scroll.content.anchoredPosition = new Vector2(scroll.content.anchoredPosition.x, 0f);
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
                    Choice("ANTI-ALIASING", () => GameSettings.AaNames[(int)GameSettings.AntiAliasing],
                        d => GameSettings.AntiAliasing = (GameSettings.AaMode)Wrap((int)GameSettings.AntiAliasing + d, GameSettings.AaNames.Length));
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
                    for (int i = 0; i < 4; i++)
                        KeyRow($"ABILITY {i + 1}", GameAction.Ability1 + i);
                    KeyRow("ATTACK MOVE  (+ LEFT CLICK)", GameAction.AttackMove);
                    KeyRow("STOP", GameAction.Stop);
                    KeyRow("HOLD POSITION", GameAction.Hold);
                    KeyRow("SHOP", GameAction.Shop);
                    for (int i = 0; i < 6; i++)
                        KeyRow($"ITEM {i + 1}", GameAction.Item1 + i);
                    KeyRow("CENTER CAMERA ON HERO", GameAction.CenterCamera);
                    KeyRow("CAMERA UP", GameAction.CameraUp);
                    KeyRow("CAMERA DOWN", GameAction.CameraDown);
                    KeyRow("CAMERA LEFT", GameAction.CameraLeft);
                    KeyRow("CAMERA RIGHT", GameAction.CameraRight);
                    KeyRow("TOWN PORTAL SCROLL", GameAction.Teleport);
                    Info("MOVE / ATTACK", "RIGHT CLICK");
                    Info("CONFIRM / CANCEL TARGET", "LEFT CLICK  /  RIGHT CLICK");
                    Info("LEARN ABILITY", "CTRL + ABILITY KEY");
                    Info("PING ON MINIMAP", "ALT + LEFT CLICK");
                    Info("MOVE CAMERA", "SCREEN EDGE  ·  MIDDLE MOUSE");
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

        /// <summary>Строка переназначения: клик — «нажмите клавишу», Esc или клик мышью — отмена.</summary>
        private void KeyRow(string label, GameAction action)
        {
            GameObject row = Row(keyTemplate, label);
            var button = Find<Button>(row, "Bind");
            var text = button.GetComponentInChildren<TMP_Text>();
            button.onClick.AddListener(() =>
            {
                Click();
                StartCapture(action);
            });
            refreshers.Add(() =>
            {
                bool waiting = capturing == action;
                text.SetText(waiting ? "PRESS A KEY  ·  ESC" : KeyBindings.Label(action));
                if (theme != null) text.color = waiting ? theme.goldLight : theme.cream;
            });
        }

        private void StartCapture(GameAction action)
        {
            capturing = action;
            captureFrame = Time.frameCount;
            // Снимаем выделение с кнопки, иначе Space/Enter «нажмут» её снова сразу после назначения.
            if (UnityEngine.EventSystems.EventSystem.current != null)
                UnityEngine.EventSystems.EventSystem.current.SetSelectedGameObject(null);
            KeyBindings.BeginCapture();
            Refresh();
        }

        private void StopCapture()
        {
            if (capturing == null) return;
            capturing = null;
            KeyBindings.EndCapture();
            Refresh();
        }

        private void Update()
        {
            if (capturing == null)
                return;
            Keyboard kb = Keyboard.current;
            Mouse mouse = Mouse.current;
            if (kb != null && kb.escapeKey.wasPressedThisFrame)
            {
                StopCapture();
                return;
            }
            // Клик мышью мимо — отмена (клик по другой строке тут же начнёт её назначение).
            if (mouse != null && Time.frameCount != captureFrame &&
                (mouse.leftButton.wasPressedThisFrame || mouse.rightButton.wasPressedThisFrame))
            {
                StopCapture();
                return;
            }
            Key key = KeyBindings.PollPressedKey();
            if (key == Key.None)
                return;
            GameAction action = capturing.Value;
            StopCapture();
            KeyBindings.Set(action, key);
            Click();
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
