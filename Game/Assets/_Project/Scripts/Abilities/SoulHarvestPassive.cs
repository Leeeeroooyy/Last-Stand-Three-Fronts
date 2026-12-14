using LastStand.Core;
using UnityEngine;

namespace LastStand.Abilities
{
    /// <summary>
    /// Пассив «жатва душ»: герой собирает души врагов, погибших рядом с ним (или убитых им самим где угодно).
    /// Каждая душа даёт урон атаки; при смерти героя часть душ теряется. Способности героя могут усиливаться
    /// от числа душ (<see cref="SoulHarvestRunner.Souls"/>). Поведение — <see cref="SoulHarvestRunner"/>.
    /// </summary>
    [CreateAssetMenu(menuName = "Last Stand/Abilities/Soul Harvest (passive)", fileName = "Ability_SoulHarvest")]
    public sealed class SoulHarvestPassive : PassiveAbility
    {
        [Header("Души")]
        [Tooltip("Враг, погибший в этом радиусе от героя, отдаёт душу.")]
        public float collectRadius = 9f;
        [Tooltip("Душ за вражеского героя (за остальных — одна).")]
        [Min(1)] public int heroSouls = 4;
        [Tooltip("Доля душ, теряемая при смерти героя.")]
        [Range(0f, 1f)] public float lossOnDeath = 0.5f;

        [Header("По уровням")]
        public float[] maxSouls = { 12f, 20f, 28f, 36f };
        [Tooltip("Урон атаки за одну душу.")]
        public float[] damagePerSoul = { 1f, 1.5f, 2f, 2.5f };

        [Header("Визуал")]
        [Tooltip("Вспышка на герое, когда он получает душу.")]
        public GameObject gainVfx;

        public override void Attach(HeroAbilities owner, int slot)
        {
            var runner = owner.GetComponent<SoulHarvestRunner>();
            if (runner == null)
                runner = owner.gameObject.AddComponent<SoulHarvestRunner>();
            runner.Bind(this, owner, slot);
        }

        public int MaxSouls(int level) => Mathf.RoundToInt(CombatMath.ByLevel(maxSouls, level));

        public override string GetTooltip(int level) =>
            $"{description}\n\n+{CombatMath.ByLevel(damagePerSoul, level):0.#} attack damage per soul  ·  up to {MaxSouls(level)} souls  ·  " +
            $"hero: {heroSouls} souls  ·  loses {lossOnDeath * 100f:0}% on death";
    }
}
