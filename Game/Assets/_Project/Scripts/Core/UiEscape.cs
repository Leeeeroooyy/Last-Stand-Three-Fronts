using System;
using System.Collections.Generic;
using UnityEngine;

namespace LastStand.Core
{
    /// <summary>
    /// Окна, которые закрываются по Esc раньше, чем открывается меню паузы (магазин и т.п.).
    /// Обработчик возвращает true, если что-то закрыл.
    /// </summary>
    public static class UiEscape
    {
        private static readonly List<Func<bool>> handlers = new List<Func<bool>>(4);

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => handlers.Clear();

        public static void Register(Func<bool> handler)
        {
            if (handler != null && !handlers.Contains(handler))
                handlers.Add(handler);
        }

        public static void Unregister(Func<bool> handler) => handlers.Remove(handler);

        /// <summary>Закрыть верхнее открытое окно. false — закрывать нечего.</summary>
        public static bool TryClose()
        {
            for (int i = handlers.Count - 1; i >= 0; i--)
                if (handlers[i]())
                    return true;
            return false;
        }
    }
}
