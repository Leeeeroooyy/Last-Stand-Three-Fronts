using System;
using System.Collections.Generic;
using System.Reflection;
using LastStand.Abilities;
using LastStand.Core;

namespace LastStand.Bots
{
    /// <summary>
    /// Что бот знает о способности: обездвиживает ли (оглушение, корни, немота), замедляет ли, сколько урона наносит,
    /// прыжок ли это. Считывается из полей описания способности (StatusEffectData, массив damage) — новые способности
    /// бот понимает без доработки кода. Результат кэшируется на каждую способность.
    /// </summary>
    public sealed class BotAbilityInfo
    {
        private static readonly Dictionary<AbilityDefinition, BotAbilityInfo> cache = new Dictionary<AbilityDefinition, BotAbilityInfo>();

        /// <summary>Оглушает, обездвиживает или не даёт колдовать.</summary>
        public bool Disables { get; private set; }
        /// <summary>Замедляет.</summary>
        public bool Slows { get; private set; }
        /// <summary>Перемещает героя (прыжок): годится и чтобы догнать, и чтобы убежать.</summary>
        public bool IsLeap { get; private set; }
        private float[] damage;

        /// <summary>Урон способности на уровне (0 — урона нет или он не описан полем damage).</summary>
        public float Damage(int level) => damage != null ? CombatMath.ByLevel(damage, level) : 0f;

        public static BotAbilityInfo Of(AbilityDefinition def)
        {
            if (def == null)
                return Empty;
            if (cache.TryGetValue(def, out BotAbilityInfo info))
                return info;
            info = new BotAbilityInfo { IsLeap = def is LeapAbility };
            const UnitStates disabling = UnitStates.Stunned | UnitStates.Rooted | UnitStates.Silenced;
            foreach (FieldInfo field in def.GetType().GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                try
                {
                    if (field.FieldType == typeof(StatusEffectData) && field.GetValue(def) is StatusEffectData status && status.isDebuff)
                    {
                        if ((status.states & disabling) != 0) info.Disables = true;
                        if (status.moveSpeedPercent < 0f) info.Slows = true;
                    }
                    else if (field.FieldType == typeof(float[]) && field.Name == "damage")
                        info.damage = field.GetValue(def) as float[];
                }
                catch (Exception)
                {
                    // Поле не читается — просто не учитываем его.
                }
            }
            cache[def] = info;
            return info;
        }

        private static readonly BotAbilityInfo Empty = new BotAbilityInfo();
    }
}
