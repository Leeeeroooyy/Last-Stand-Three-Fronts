using LastStand.Abilities;
using LastStand.Core;
using LastStand.Match;
using UnityEngine;
using UnityEngine.InputSystem;

namespace LastStand.Controls
{
    /// <summary>
    /// Клавиши для тестирования (только в редакторе и отладочных / development-сборках):
    /// F5 — полное здоровье, мана и сброс перезарядок героя; F6 — убить своего героя (проверка возрождения);
    /// F7 — +1000 золота; F8 — +1 уровень героя;
    /// F9 — разрушить вражеский Ancient (проверка победы); F10 — свой Ancient (проверка поражения);
    /// F11 — следующая погода (ясно → дождь → туман → гроза).
    /// Нажатие уходит приказом (PlayerCommands.Cheat): в сетевой игре его исполняет сервер над героем
    /// отправителя, у клиента меняются только копии — поэтому сам клиент ничего не трогает. Сервер обычной
    /// (не отладочной) сборки такие приказы отклоняет.
    /// </summary>
    public sealed class DevCheats : MonoBehaviour
    {
        public const int Restore = 5, KillHero = 6, Gold = 7, Level = 8, WinMatch = 9, LoseMatch = 10, NextWeather = 11;

        /// <summary>Этот процесс может исполнять клавиши для тестирования (редактор или отладочная сборка).</summary>
        public static bool Enabled =>
#if UNITY_EDITOR
            true;
#else
            Debug.isDebugBuild;
#endif

        private void Awake()
        {
            if (!Enabled)
                Destroy(this);
        }

        private void Update()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null || MatchManager.Instance == null)
                return;
            if (kb.f5Key.wasPressedThisFrame) PlayerCommands.Cheat(Restore);
            if (kb.f6Key.wasPressedThisFrame) PlayerCommands.Cheat(KillHero);
            if (kb.f7Key.wasPressedThisFrame) PlayerCommands.Cheat(Gold);
            if (kb.f8Key.wasPressedThisFrame) PlayerCommands.Cheat(Level);
            if (kb.f9Key.wasPressedThisFrame) PlayerCommands.Cheat(WinMatch);
            if (kb.f10Key.wasPressedThisFrame) PlayerCommands.Cheat(LoseMatch);
            if (kb.f11Key.wasPressedThisFrame) PlayerCommands.Cheat(NextWeather);
        }

        /// <summary>Исполнить клавишу для участника (вызывает PlayerCommandExecutor у того, кто ведёт матч).</summary>
        public static bool Apply(int code, MatchPlayer player)
        {
            if (!Enabled || player == null)
                return false;
            Unit hero = player.Hero;
            switch (code)
            {
                case Restore:
                {
                    if (hero == null) return false;
                    hero.Heal(hero.MaxHealth);
                    hero.RestoreMana(hero.MaxMana);
                    var abilities = hero.GetComponent<HeroAbilities>();
                    if (abilities != null)
                        for (int i = 0; i < abilities.Count; i++)
                            abilities[i].ResetCooldown();
                    Debug.Log($"[Cheat] {player}: герой восстановлен, перезарядки сброшены.");
                    return true;
                }
                case KillHero:
                    if (hero == null || !hero.IsAlive) return false;
                    hero.Kill();
                    Debug.Log($"[Cheat] {player}: герой убит (проверка возрождения).");
                    return true;
                case Gold:
                {
                    var progression = hero != null ? hero.GetComponent<Heroes.HeroProgression>() : null;
                    if (progression == null) return false;
                    progression.AddGold(1000);
                    Debug.Log($"[Cheat] {player}: +1000 золота.");
                    return true;
                }
                case Level:
                {
                    var progression = hero != null ? hero.GetComponent<Heroes.HeroProgression>() : null;
                    if (progression == null) return false;
                    progression.GrantLevel();
                    Debug.Log($"[Cheat] {player}: уровень героя {progression.Level}.");
                    return true;
                }
                case WinMatch:
                    DestroyAncient(CombatMath.Opponent(player.Team));
                    return true;
                case LoseMatch:
                    DestroyAncient(player.Team);
                    return true;
                case NextWeather:
                {
                    WeatherSystem weather = WeatherSystem.Instance;
                    if (weather == null) return false;
                    var next = (WeatherKind)(((int)weather.Current + 1) % 4);
                    weather.Force(next);
                    Debug.Log($"[Cheat] Погода: {next}.");
                    return true;
                }
            }
            return false;
        }

        private static void DestroyAncient(Map.TeamSide side)
        {
            var units = UnitRegistry.All;
            for (int i = units.Count - 1; i >= 0; i--)
            {
                Unit u = units[i];
                if (u.Kind == UnitKind.Ancient && u.Team == side && u.IsAlive)
                {
                    u.SetProtected(false);
                    u.Kill();
                    Debug.Log($"[Cheat] Ancient стороны {side} разрушен.");
                }
            }
        }
    }
}
