using System;
using UnityEngine;

namespace LastStand.Core
{
    /// <summary>
    /// «Агр» как в Dota 2: герой, который отдал приказ атаковать вражеского героя (или ударил его атакой),
    /// на короткое время перетягивает на себя крипов и башни противника поблизости.
    /// Источник — HeroController (приказ) и Unit (удар); слушают CreepAI и TowerAI.
    /// </summary>
    public static class HeroAggro
    {
        /// <summary>attacker — герой-агрессор, victim — вражеский герой, на которого он напал.</summary>
        public static event Action<Unit, Unit> Triggered;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Triggered = null;

        public static void Raise(Unit attacker, Unit victim)
        {
            if (attacker == null || victim == null || !attacker.IsHero || !victim.IsHero || !attacker.IsAlive)
                return;
            if (!CombatMath.IsEnemy(attacker.Team, victim.Team))
                return;
            Triggered?.Invoke(attacker, victim);
        }
    }
}
