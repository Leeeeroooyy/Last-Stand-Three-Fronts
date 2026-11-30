using System;
using UnityEngine;

namespace LastStand.Match
{
    /// <summary>
    /// Числа возрождения героев. Хранится в MatchConfig (раздел Respawn).
    /// Время = min(предел, база + за уровень × (уровень − 1) + за минуту × минуты матча);
    /// в фазе Last Stand (после 15:00 по умолчанию) результат умножается на lastStandMultiplier.
    /// </summary>
    [Serializable]
    public sealed class RespawnSettings
    {
        [Header("Время возрождения")]
        [Tooltip("Базовое время возрождения героя 1-го уровня, с.")]
        [Min(0f)] public float baseTime = 6f;
        [Tooltip("Добавка за каждый уровень героя выше первого, с.")]
        [Min(0f)] public float perHeroLevel = 2f;
        [Tooltip("Добавка за каждую минуту матча, с (время подготовки не считается).")]
        [Min(0f)] public float perMatchMinute = 0.25f;
        [Tooltip("Предел времени возрождения до множителя Last Stand, с.")]
        [Min(0f)] public float maxTime = 60f;

        [Header("Last Stand")]
        [Tooltip("Время матча, с которого начинается фаза Last Stand, с (15:00 = 900).")]
        [Min(0f)] public float lastStandStartTime = 900f;
        [Tooltip("Множитель времени возрождения в фазе Last Stand.")]
        [Min(1f)] public float lastStandMultiplier = 2f;

        /// <summary>
        /// Время возрождения героя, с.
        /// </summary>
        /// <param name="heroLevel">Уровень героя на момент смерти.</param>
        /// <param name="matchTime">Время матча, с (отрицательное во время подготовки).</param>
        /// <param name="lastStand">Идёт ли фаза Last Stand.</param>
        public float Evaluate(int heroLevel, float matchTime, bool lastStand)
        {
            float minutes = Mathf.Max(0f, matchTime) / 60f;
            float time = baseTime + perHeroLevel * Mathf.Max(0, heroLevel - 1) + perMatchMinute * minutes;
            time = Mathf.Min(time, maxTime);
            if (lastStand)
                time *= Mathf.Max(1f, lastStandMultiplier);
            return Mathf.Max(0f, time);
        }
    }
}
