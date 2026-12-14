using System.Globalization;
using LastStand.Audio;
using LastStand.Controls;
using LastStand.Core;
using LastStand.Heroes;
using LastStand.Match;
using TMPro;
using UnityEngine;

namespace LastStand.UI
{
    /// <summary>
    /// Сообщения по центру: обратный отсчёт до боя, «битва началась», ошибки приказов (нет маны и т.п.).
    /// </summary>
    public sealed class CenterMessageView : MonoBehaviour
    {
        [SerializeField] private TMP_Text headline;
        [SerializeField] private TMP_Text kicker;
        [SerializeField] private CanvasGroup headlineGroup;
        [SerializeField] private TMP_Text errorText;
        [SerializeField] private CanvasGroup errorGroup;

        private PlayerCommander commander;
        private float errorUntil;
        private float headlineUntil;
        private int lastCountdown = int.MinValue;
        private bool announcedStart;

        private void Start()
        {
            errorGroup.alpha = 0f;
            headlineGroup.alpha = 0f;
        }

        private void OnEnable()
        {
            MatchManager.LastStandStarted += OnLastStandStarted;
            WeatherSystem.WarningIssued += OnWeatherWarning;
            WeatherSystem.Changed += OnWeatherChanged;
            SoulPath.SoulAppeared += OnSoulAppeared;
            SoulPath.ShrineReached += OnShrineReached;
            SoulPath.SoulDestroyed += OnSoulDestroyed;
        }

        private void OnDisable()
        {
            MatchManager.LastStandStarted -= OnLastStandStarted;
            WeatherSystem.WarningIssued -= OnWeatherWarning;
            WeatherSystem.Changed -= OnWeatherChanged;
            SoulPath.SoulAppeared -= OnSoulAppeared;
            SoulPath.ShrineReached -= OnShrineReached;
            SoulPath.SoulDestroyed -= OnSoulDestroyed;
            if (commander != null) commander.Notify -= ShowError;
            commander = null;
        }

        private void OnLastStandStarted()
        {
            MatchManager match = MatchManager.Instance;
            float multiplier = match != null && match.Config != null && match.Config.respawn != null
                ? match.Config.respawn.lastStandMultiplier
                : 2f;
            // Знак «×» может отсутствовать в шрифте — используется латинская «x».
            ShowHeadline("LAST STAND", "RESPAWN TIME x" + multiplier.ToString("0.##", CultureInfo.InvariantCulture), 3.5f);
        }

        private void OnWeatherWarning(Core.WeatherKind next, float seconds)
        {
            string name = next == Core.WeatherKind.Clear ? "THE SKIES CLEAR" : $"{WeatherHudView.NameOf(next)} APPROACHES";
            ShowHeadline($"WEATHER CHANGES IN {Mathf.CeilToInt(seconds)} SECONDS", name, 3.5f);
        }

        private void OnWeatherChanged(Core.WeatherKind kind)
        {
            string effect = WeatherHudView.EffectOf(kind, WeatherSystem.Instance != null ? WeatherSystem.Instance.Settings : null);
            ShowHeadline(string.IsNullOrEmpty(effect) ? "THE WEATHER CALMS" : effect, WeatherHudView.NameOf(kind), 3.2f);
        }

        // ---------- Путь души ----------

        private static Unit LocalHero => MatchManager.Instance != null ? MatchManager.Instance.LocalHero : null;

        private void OnSoulAppeared(Unit hero, Unit soul)
        {
            if (hero != null && hero == LocalHero)
                ShowHeadline("YOUR SOUL RISES", "REACH A FOREST SHRINE", 3f);
        }

        private void OnShrineReached(Unit hero, Vector3 shrine, float saved, float remaining)
        {
            if (hero != null && hero == LocalHero)
                ShowHeadline("SHRINE REACHED", "RESPAWN -" + Mathf.RoundToInt(saved).ToString(CultureInfo.InvariantCulture) + "S", 3f);
        }

        private void OnSoulDestroyed(Unit hero, Unit killer)
        {
            Unit local = LocalHero;
            if (hero == null || local == null)
                return;
            if (hero == local)
                ShowHeadline("YOUR SOUL WAS DESTROYED", "NO SHRINE THIS TIME", 3f);
            else if (killer == local)
                ShowHeadline("ENEMY SOUL DESTROYED", hero.DisplayName.ToUpperInvariant(), 2.2f);
        }

        public void ShowError(string message)
        {
            errorText.SetText(message);
            if (Time.unscaledTime > errorUntil - 1.3f)
                GameAudio.PlayUi(error: true);
            errorUntil = Time.unscaledTime + 1.6f;
            errorGroup.alpha = 1f;
        }

        private void ShowHeadline(string top, string message, float duration)
        {
            if (kicker != null) kicker.SetText(top);
            headline.SetText(message);
            headlineUntil = Time.unscaledTime + duration;
            headlineGroup.alpha = 1f;
            headline.rectTransform.localScale = Vector3.one * 1.15f;
        }

        private void Update()
        {
            if (commander == null && PlayerCommander.Instance != null)
            {
                commander = PlayerCommander.Instance;
                commander.Notify += ShowError;
            }

            MatchManager match = MatchManager.Instance;
            if (match != null)
            {
                if (match.Phase == MatchPhase.PreGame)
                {
                    int left = Mathf.CeilToInt(-match.MatchTime);
                    if (left != lastCountdown && left <= 5 && left > 0)
                    {
                        lastCountdown = left;
                        ShowHeadline("THE BATTLE BEGINS IN", left.ToString(), 1.1f);
                    }
                }
                else if (match.Phase == MatchPhase.Playing && !announcedStart)
                {
                    announcedStart = true;
                    ShowHeadline("THE CREEPS MARCH", "DEFEND THE THREE FRONTS", 2.4f);
                }
            }

            float dt = Time.unscaledDeltaTime;
            if (Time.unscaledTime > errorUntil)
                errorGroup.alpha = Mathf.MoveTowards(errorGroup.alpha, 0f, dt * 3f);
            if (Time.unscaledTime > headlineUntil)
                headlineGroup.alpha = Mathf.MoveTowards(headlineGroup.alpha, 0f, dt * 2.5f);
            headline.rectTransform.localScale = Vector3.Lerp(headline.rectTransform.localScale, Vector3.one, 1f - Mathf.Exp(-10f * dt));
        }
    }
}
