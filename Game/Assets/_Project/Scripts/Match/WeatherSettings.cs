using System;
using LastStand.Core;
using UnityEngine;

namespace LastStand.Match
{
    /// <summary>
    /// Переменчивая погода (high-concept, «Proměnlivé počasí»): каждые 4 минуты погода меняется, за 30 секунд
    /// игра предупреждает. Дождь замедляет всех на 10 % и ослабляет огонь, туман сокращает обзор героев и башен,
    /// гроза — дождь с молниями, которые бьют героев на открытой местности.
    /// </summary>
    [Serializable]
    public sealed class WeatherSettings
    {
        public bool enabled = true;
        [Tooltip("Время матча первой смены погоды, с (до неё — ясно).")]
        public float firstChangeTime = 240f;
        [Tooltip("Погода меняется каждые N секунд.")]
        public float changeInterval = 240f;
        [Tooltip("За сколько секунд до смены предупреждать игроков.")]
        public float warningTime = 30f;
        [Tooltip("Плавный переход визуала между погодами, с.")]
        public float transitionTime = 6f;
        [Tooltip("Веса выбора следующей погоды: ясно, дождь, туман, гроза. Текущая погода не повторяется.")]
        public float[] weights = { 0.7f, 1f, 1f, 1f };

        [Header("Дождь")]
        [Tooltip("Скорость движения всех юнитов, %.")]
        public float rainMoveSpeedPercent = -10f;
        [Tooltip("Множитель урона огнём.")]
        public float rainFireMultiplier = 0.7f;

        [Header("Туман")]
        [Tooltip("Множитель дальности обзора героев и башен.")]
        public float fogVisionMultiplier = 0.6f;

        [Header("Гроза (дождь + молнии)")]
        public float lightningIntervalMin = 7f;
        public float lightningIntervalMax = 13f;
        [Tooltip("Метка на земле до удара — успеть отойти, с.")]
        public float lightningWarning = 1.1f;
        public float lightningRadius = 2f;
        public float lightningDamage = 120f;
        [Tooltip("Открытая местность: ни одного дерева ближе, м.")]
        public float openGroundRadius = 4.5f;
        public GameObject lightningTelegraphVfx;
        public GameObject lightningStrikeVfx;
        public AudioClip[] thunder;

        public float Weight(WeatherKind kind)
        {
            int i = (int)kind;
            return weights != null && i < weights.Length ? Mathf.Max(0f, weights[i]) : 1f;
        }
    }
}
