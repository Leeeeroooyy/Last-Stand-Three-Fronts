using System;
using UnityEngine;

namespace LastStand.Core
{
    /// <summary>Погода на карте (см. high-concept: «Proměnlivé počasí»).</summary>
    public enum WeatherKind
    {
        Clear = 0,
        Rain = 1,
        Fog = 2,
        Storm = 3
    }

    /// <summary>
    /// Игровые последствия текущей погоды — глобальные модификаторы, которые читают Unit (скорость, огненный урон)
    /// и туман войны (дальность обзора). Значения выставляет WeatherSystem матча; вне матча — ясно, без эффектов.
    /// </summary>
    public static class WeatherEffects
    {
        public static WeatherKind Current { get; private set; } = WeatherKind.Clear;

        /// <summary>Прибавка к скорости движения всех юнитов, % (дождь: −10).</summary>
        public static float MoveSpeedPercent { get; private set; }

        /// <summary>Множитель урона с элементом «Огонь» (дождь ослабляет огонь).</summary>
        public static float FireDamageMultiplier { get; private set; } = 1f;

        /// <summary>Множитель дальности обзора героев и башен (туман).</summary>
        public static float VisionMultiplier { get; private set; } = 1f;

        /// <summary>Погода сменилась (эффекты уже применены).</summary>
        public static event Action<WeatherKind> Changed;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Changed = null;
            Reset();
        }

        /// <summary>Применить погоду и её модификаторы ко всем юнитам.</summary>
        public static void Set(WeatherKind kind, float moveSpeedPercent, float fireDamageMultiplier, float visionMultiplier)
        {
            Current = kind;
            MoveSpeedPercent = moveSpeedPercent;
            FireDamageMultiplier = Mathf.Max(0f, fireDamageMultiplier);
            VisionMultiplier = Mathf.Clamp(visionMultiplier, 0.1f, 2f);

            var units = UnitRegistry.All;
            for (int i = 0; i < units.Count; i++)
                if (units[i] != null)
                    units[i].RefreshStats();
            Changed?.Invoke(kind);
        }

        /// <summary>Ясная погода без модификаторов (конец матча, выход в меню).</summary>
        public static void Reset()
        {
            Current = WeatherKind.Clear;
            MoveSpeedPercent = 0f;
            FireDamageMultiplier = 1f;
            VisionMultiplier = 1f;
        }

        /// <summary>Обзор юнита с учётом погоды: туман сокращает обзор героев и башен.</summary>
        public static float VisionRange(Unit unit, float baseRange)
        {
            if (unit == null || Mathf.Approximately(VisionMultiplier, 1f))
                return baseRange;
            return unit.IsHero || unit.Kind == UnitKind.Tower ? baseRange * VisionMultiplier : baseRange;
        }
    }
}
