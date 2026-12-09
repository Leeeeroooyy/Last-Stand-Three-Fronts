using System;
using UnityEngine;

namespace LastStand.Core
{
    /// <summary>Пауза матча: останавливает время и звук. Меню паузы открывается по запросу (Esc).</summary>
    public static class GamePause
    {
        public static bool IsPaused { get; private set; }

        /// <summary>
        /// Останавливает ли пауза время. В сетевой игре — нет: матч идёт у всех, меню паузы только
        /// закрывает управление у этого игрока (ставит NetworkSession).
        /// </summary>
        public static bool FreezesTime { get; set; } = true;

        /// <summary>Игрок нажал Esc без активного прицеливания — открыть/закрыть меню паузы.</summary>
        public static event Action ToggleRequested;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            IsPaused = false;
            ToggleRequested = null;
            FreezesTime = true;
        }

        public static void RequestToggle() => ToggleRequested?.Invoke();

        public static void Set(bool paused)
        {
            if (IsPaused == paused)
                return;
            IsPaused = paused;
            if (!FreezesTime)
                return;
            Time.timeScale = paused ? 0f : 1f;
            AudioListener.pause = paused;
        }
    }
}
