using System;
using UnityEngine;

namespace LastStand.Match
{
    /// <summary>
    /// Числа «Пути души». Хранится в MatchConfig (раздел Soul Path).
    /// После смерти героя появляется медленная душа, которую игрок ведёт к святилищу в лесу.
    /// Дошла — оставшееся время возрождения сокращается на долю от полного времени (30 %).
    /// Вражеские герои видят душу (по туману войны) и могут её убить — тогда обычное возрождение.
    /// </summary>
    [Serializable]
    public sealed class SoulPathSettings
    {
        [Tooltip("Включить механику.")]
        public bool enabled = true;

        [Header("Награда")]
        [Tooltip("На какую долю полного времени возрождения его сокращает святилище (0.3 = 30 %).")]
        [Range(0f, 1f)] public float respawnReduction = 0.3f;
        [Tooltip("Сколько секунд возрождения остаётся самое меньшее после святилища.")]
        [Min(0f)] public float minRespawnLeft = 1f;
        [Tooltip("Радиус святилища: душа ближе этого к его центру — дошла, м.")]
        [Min(0.5f)] public float shrineRadius = 4f;

        [Header("Появление")]
        [Tooltip("Через сколько секунд после смерти появляется душа (тело как раз исчезает).")]
        [Min(0f)] public float spawnDelay = 2f;
        [Tooltip("Душа не появляется, если до возрождения остаётся меньше этого, с.")]
        [Min(0f)] public float minRespawnForSoul = 6f;

        [Header("Душа")]
        [Tooltip("Скорость души, м/с (герой ≈ 6).")]
        [Min(0.5f)] public float moveSpeed = 3.2f;
        [Tooltip("Здоровье души героя 1-го уровня.")]
        [Min(1f)] public float baseHealth = 120f;
        [Tooltip("Добавка здоровья за каждый уровень героя выше первого.")]
        [Min(0f)] public float healthPerLevel = 20f;
        public float armor;
        [Tooltip("Обзор души, м (что видит её команда вокруг неё).")]
        [Min(0f)] public float visionRange = 6f;
    }
}
