using System;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;

namespace LastStand.Core
{
    /// <summary>Действия игрока, которые можно переназначить.</summary>
    public enum GameAction
    {
        Ability1, Ability2, Ability3, Ability4,
        AttackMove, Stop, Hold,
        Shop,
        Item1, Item2, Item3, Item4, Item5, Item6,
        CenterCamera,
        CameraUp, CameraDown, CameraLeft, CameraRight,
        Teleport
    }

    /// <summary>
    /// Переназначаемые клавиши. Хранятся в PlayerPrefs как физические клавиши (Key) — поэтому
    /// не зависят от раскладки: «Q» остаётся той же клавишей и на русской раскладке.
    /// Мышь, Esc, Enter, Ctrl (изучение способностей), Alt (сигнал на миникарте) и F5–F10 (отладка) зарезервированы.
    /// </summary>
    public static class KeyBindings
    {
        private const string Prefix = "ls.key.";

        private static readonly Key[] Defaults =
        {
            Key.Q, Key.W, Key.E, Key.R,
            Key.A, Key.S, Key.H,
            Key.B,
            Key.Digit1, Key.Digit2, Key.Digit3, Key.Digit4, Key.Digit5, Key.Digit6,
            Key.Space,
            Key.UpArrow, Key.DownArrow, Key.LeftArrow, Key.RightArrow,
            Key.T
        };

        public static readonly int Count = Defaults.Length;

        private static Key[] cache;
        private static int lastCaptureFrame = -1;

        /// <summary>Окно настроек ждёт нажатия клавиши — остальные обработчики клавиатуры молчат (особенно Esc).</summary>
        public static bool Capturing { get; private set; }

        /// <summary>Esc в этом кадре уже занят окном назначения клавиш.</summary>
        public static bool BlocksInput => Capturing || lastCaptureFrame == Time.frameCount;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            cache = null;
            Capturing = false;
            lastCaptureFrame = -1;
        }

        public static Key Get(GameAction action)
        {
            Load();
            return cache[(int)action];
        }

        /// <summary>Назначить клавишу. Если она уже занята другим действием — действия меняются клавишами.</summary>
        public static void Set(GameAction action, Key key)
        {
            if (IsReserved(key)) return;
            Load();
            int index = (int)action;
            Key previous = cache[index];
            if (previous == key) return;
            for (int i = 0; i < cache.Length; i++)
            {
                if (i != index && cache[i] == key)
                {
                    cache[i] = previous;
                    PlayerPrefs.SetInt(Prefix + (GameAction)i, (int)previous);
                }
            }
            cache[index] = key;
            PlayerPrefs.SetInt(Prefix + action, (int)key);
            GameSettings.NotifyChanged();
        }

        public static void ResetAll()
        {
            for (int i = 0; i < Count; i++)
                PlayerPrefs.DeleteKey(Prefix + (GameAction)i);
            cache = null;
        }

        private static void Load()
        {
            if (cache != null) return;
            cache = new Key[Count];
            for (int i = 0; i < Count; i++)
            {
                var key = (Key)PlayerPrefs.GetInt(Prefix + (GameAction)i, (int)Defaults[i]);
                cache[i] = Enum.IsDefined(typeof(Key), key) && !IsReserved(key) ? key : Defaults[i];
            }
        }

        // ---------- Опрос ----------

        private static KeyControl Control(GameAction action)
        {
            Keyboard kb = Keyboard.current;
            Key key = Get(action);
            return kb != null && key != Key.None ? kb[key] : null;
        }

        public static bool Pressed(GameAction action)
        {
            if (BlocksInput) return false; // нажатие, которым только что назначили клавишу, не должно сработать в игре
            KeyControl c = Control(action);
            return c != null && c.wasPressedThisFrame;
        }

        public static bool Held(GameAction action)
        {
            if (Capturing) return false;
            KeyControl c = Control(action);
            return c != null && c.isPressed;
        }

        // ---------- Назначение ----------

        public static bool IsReserved(Key key) => key switch
        {
            Key.None or Key.Escape or Key.Enter or Key.NumpadEnter or
                Key.LeftCtrl or Key.RightCtrl or Key.LeftAlt or Key.RightAlt or
                Key.LeftMeta or Key.RightMeta or Key.ContextMenu or Key.PrintScreen or
                Key.F5 or Key.F6 or Key.F7 or Key.F8 or Key.F9 or Key.F10 or Key.F11 => true,
            _ => false
        };

        public static void BeginCapture() => Capturing = true;

        public static void EndCapture()
        {
            Capturing = false;
            lastCaptureFrame = Time.frameCount;
        }

        /// <summary>Первая нажатая в этом кадре клавиша, которую можно назначить (Key.None — нет такой).</summary>
        public static Key PollPressedKey()
        {
            Keyboard kb = Keyboard.current;
            if (kb == null) return Key.None;
            foreach (KeyControl k in kb.allKeys)
                if (k != null && k.wasPressedThisFrame && !IsReserved(k.keyCode))
                    return k.keyCode;
            return Key.None;
        }

        // ---------- Подписи ----------

        /// <summary>Полное название клавиши для настроек («SPACE», «UP ARROW»).</summary>
        public static string Label(GameAction action) => Name(Get(action), false);

        /// <summary>Короткая подпись для иконок HUD («SPC», «↑» не используем — шрифт может не содержать стрелок).</summary>
        public static string Short(GameAction action) => Name(Get(action), true);

        public static string Name(Key key, bool compact)
        {
            if (key >= Key.A && key <= Key.Z) return key.ToString();
            if (key >= Key.Digit1 && key <= Key.Digit0) return key == Key.Digit0 ? "0" : ((int)(key - Key.Digit1) + 1).ToString();
            if (key >= Key.Numpad0 && key <= Key.Numpad9) return (compact ? "N" : "NUM ") + (int)(key - Key.Numpad0);
            if (key >= Key.F1 && key <= Key.F12) return "F" + ((int)(key - Key.F1) + 1);
            return key switch
            {
                Key.Space => compact ? "SPC" : "SPACE",
                Key.UpArrow => compact ? "UP" : "UP ARROW",
                Key.DownArrow => compact ? "DN" : "DOWN ARROW",
                Key.LeftArrow => compact ? "LT" : "LEFT ARROW",
                Key.RightArrow => compact ? "RT" : "RIGHT ARROW",
                Key.LeftShift => compact ? "SHF" : "LEFT SHIFT",
                Key.RightShift => compact ? "SHF" : "RIGHT SHIFT",
                Key.Tab => "TAB",
                Key.CapsLock => compact ? "CAP" : "CAPS LOCK",
                Key.Backspace => compact ? "BS" : "BACKSPACE",
                Key.Backquote => "`",
                Key.Minus => "-",
                Key.Equals => "=",
                Key.LeftBracket => "[",
                Key.RightBracket => "]",
                Key.Semicolon => ";",
                Key.Quote => "'",
                Key.Comma => ",",
                Key.Period => ".",
                Key.Slash => "/",
                Key.Backslash => "\\",
                Key.NumpadPlus => compact ? "N+" : "NUM +",
                Key.NumpadMinus => compact ? "N-" : "NUM -",
                Key.NumpadMultiply => compact ? "N*" : "NUM *",
                Key.NumpadDivide => compact ? "N/" : "NUM /",
                Key.NumpadPeriod => compact ? "N." : "NUM .",
                Key.Insert => compact ? "INS" : "INSERT",
                Key.Delete => compact ? "DEL" : "DELETE",
                Key.Home => compact ? "HOM" : "HOME",
                Key.End => "END",
                Key.PageUp => compact ? "PGU" : "PAGE UP",
                Key.PageDown => compact ? "PGD" : "PAGE DOWN",
                _ => key.ToString().ToUpperInvariant()
            };
        }
    }
}
