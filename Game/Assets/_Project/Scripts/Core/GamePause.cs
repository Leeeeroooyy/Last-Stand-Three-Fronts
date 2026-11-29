using System;
using UnityEngine;

namespace LastStand.Core
{
    /// <summary>Пауза матча: останавливает время и звук. Меню паузы открывается по запросу (Esc).</summary>
    public static class GamePause
    {
        public static bool IsPaused { get; private set; }

        /// <summary>Игрок нажал Esc без активного прицеливания — открыть/закрыть меню паузы.</summary>
        public static event Action ToggleRequested;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            IsPaused = false;
            ToggleRequested = null;
        }

        public static void RequestToggle() => ToggleRequested?.Invoke();

        public static void Set(bool paused)
        {
            if (IsPaused == paused)
                return;
            IsPaused = paused;
            Time.timeScale = paused ? 0f : 1f;
            AudioListener.pause = paused;
        }
    }
}
