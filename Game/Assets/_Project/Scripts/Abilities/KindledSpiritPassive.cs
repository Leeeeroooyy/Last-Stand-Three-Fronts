using LastStand.Core;
using UnityEngine;

namespace LastStand.Abilities
{
    /// <summary>
    /// Пассив «разгорающийся дух»: каждое применённое заклинание героя добавляет заряд (до maxStacks).
    /// Каждый заряд даёт скорость атаки и скорость бега. Новое заклинание обновляет время всех зарядов.
    /// </summary>
    [CreateAssetMenu(menuName = "Last Stand/Abilities/Kindled Spirit (passive)", fileName = "Ability_KindledSpirit")]
    public sealed class KindledSpiritPassive : PassiveAbility
    {
        [Header("Заряды")]
        public string statusId = "kindled_spirit";
        [Min(1)] public int maxStacks = 3;
        public float stackDuration = 10f;

        [Header("За один заряд (по уровням)")]
        public float[] attackSpeedPerStack = { 15f, 25f, 35f, 45f };
        public float[] moveSpeedPercentPerStack = { 2f, 3f, 4f, 5f };

        [Header("Визуал")]
        [Tooltip("Эффект на герое, пока есть заряды.")]
        public GameObject auraVfx;

        [System.NonSerialized] private StatusEffectData[] cache;

        private void OnValidate() => cache = null;

        public override void Attach(HeroAbilities owner, int slot)
        {
            var runner = owner.GetComponent<KindledSpiritRunner>();
            if (runner == null)
                runner = owner.gameObject.AddComponent<KindledSpiritRunner>();
            runner.Bind(this, owner, slot);
        }

        /// <summary>Эффект для уровня и числа зарядов (кэшируется: один id — заряды меняют только данные).</summary>
        public StatusEffectData ForStacks(int level, int stacks)
        {
            level = Mathf.Clamp(level, 1, maxLevel);
            stacks = Mathf.Clamp(stacks, 1, maxStacks);
            int count = maxLevel * maxStacks;
            if (cache == null || cache.Length != count)
                cache = new StatusEffectData[count];
            int i = (level - 1) * maxStacks + (stacks - 1);
            return cache[i] ??= new StatusEffectData
            {
                id = statusId,
                isDebuff = false,
                duration = stackDuration,
                attackSpeedBonus = CombatMath.ByLevel(attackSpeedPerStack, level) * stacks,
                moveSpeedPercent = CombatMath.ByLevel(moveSpeedPercentPerStack, level) * stacks,
                attachedVfx = auraVfx,
                vfxHeight = 0f
            };
        }

        public override string GetTooltip(int level) =>
            $"{description}\n\nPer stack: attack speed +{CombatMath.ByLevel(attackSpeedPerStack, level):0}  ·  " +
            $"move speed +{CombatMath.ByLevel(moveSpeedPercentPerStack, level):0}%  ·  up to {maxStacks} stacks, {stackDuration:0.#}s";
    }
}
