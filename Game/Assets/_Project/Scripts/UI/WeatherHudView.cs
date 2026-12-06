using System.Globalization;
using LastStand.Core;
using LastStand.Match;
using TMPro;
using UnityEngine;
using UnityEngine.UI;

namespace LastStand.UI
{
    /// <summary>
    /// Плашка погоды под верхним баннером: значок и название текущей погоды, время до смены, её эффект.
    /// За 30 секунд до смены показывает надвигающуюся погоду и мигает.
    /// </summary>
    public sealed class WeatherHudView : MonoBehaviour
    {
        [SerializeField] private CanvasGroup group;
        [SerializeField] private Image icon;
        [SerializeField] private TMP_Text label;
        [SerializeField] private TMP_Text effect;
        [Tooltip("Значки: ясно, дождь, туман, гроза.")]
        [SerializeField] private Sprite[] icons = new Sprite[4];
        [SerializeField] private UiTheme theme;

        private static readonly Color RainColor = new Color(0.62f, 0.8f, 1f);
        private static readonly Color FogColor = new Color(0.84f, 0.86f, 0.9f);
        private static readonly Color StormColor = new Color(0.78f, 0.72f, 1f);
        private static readonly Color ClearColor = new Color(1f, 0.86f, 0.5f);

        private int lastSecond = -1;
        private WeatherKind lastShown = (WeatherKind)(-1);
        private bool lastWarning;

        public static string NameOf(WeatherKind kind) => kind switch
        {
            WeatherKind.Rain => "RAIN",
            WeatherKind.Fog => "FOG",
            WeatherKind.Storm => "STORM",
            _ => "CLEAR SKIES"
        };

        public static Color ColorOf(WeatherKind kind) => kind switch
        {
            WeatherKind.Rain => RainColor,
            WeatherKind.Fog => FogColor,
            WeatherKind.Storm => StormColor,
            _ => ClearColor
        };

        /// <summary>Что делает погода — короткая строка для HUD и объявлений.</summary>
        public static string EffectOf(WeatherKind kind, WeatherSettings s)
        {
            string slow = s != null ? Mathf.Abs(s.rainMoveSpeedPercent).ToString("0", CultureInfo.InvariantCulture) : "10";
            string fire = s != null ? ((1f - s.rainFireMultiplier) * 100f).ToString("0", CultureInfo.InvariantCulture) : "30";
            string sight = s != null ? ((1f - s.fogVisionMultiplier) * 100f).ToString("0", CultureInfo.InvariantCulture) : "40";
            return kind switch
            {
                WeatherKind.Rain => $"ALL UNITS {slow}% SLOWER  ·  FIRE {fire}% WEAKER",
                WeatherKind.Fog => $"HEROES AND TOWERS SEE {sight}% LESS",
                WeatherKind.Storm => $"RAIN  ·  LIGHTNING STRIKES HEROES IN THE OPEN",
                _ => string.Empty
            };
        }

        private void Update()
        {
            WeatherSystem system = WeatherSystem.Instance;
            MatchManager match = MatchManager.Instance;
            bool visible = system != null && system.Enabled && match != null && match.Phase == MatchPhase.Playing;
            group.alpha = Mathf.MoveTowards(group.alpha, visible ? 1f : 0f, Time.unscaledDeltaTime * 3f);
            if (!visible)
                return;

            bool warning = system.IsWarning;
            WeatherKind shown = warning ? system.Next : system.Current;
            int second = Mathf.CeilToInt(system.SecondsToChange);

            if (shown != lastShown || warning != lastWarning || second != lastSecond)
            {
                lastShown = shown;
                lastWarning = warning;
                lastSecond = second;
                string time = MatchManager.FormatTime(second);
                label.SetText(warning ? $"{NameOf(shown)} IN {time}" : $"{NameOf(shown)}  ·  {time}");
                if (icons != null && (int)shown < icons.Length && icons[(int)shown] != null)
                    icon.sprite = icons[(int)shown];
                icon.color = ColorOf(shown);
                effect.SetText(EffectOf(shown, system.Settings));
            }

            // Предупреждение мигает: надвигающаяся погода вот-вот сменит текущую.
            float pulse = warning ? 0.55f + 0.45f * Mathf.Abs(Mathf.Sin(Time.unscaledTime * 3.2f)) : 1f;
            Color baseColor = warning ? (theme != null ? theme.goldLight : Color.white) : (theme != null ? theme.cream : Color.white);
            label.color = new Color(baseColor.r, baseColor.g, baseColor.b, pulse);
            Color ic = icon.color;
            ic.a = pulse;
            icon.color = ic;
        }
    }
}
