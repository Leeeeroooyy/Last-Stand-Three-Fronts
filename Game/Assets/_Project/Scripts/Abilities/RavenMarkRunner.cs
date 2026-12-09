using System.Collections.Generic;
using LastStand.Core;
using UnityEngine;

namespace LastStand.Abilities
{
    /// <summary>
    /// Поведение пассива <see cref="RavenMarkPassive"/> на герое: считает атаки по целям и взрывает метки.
    /// Слушает Unit.AnyDamaged — событие приходит только там, где урон настоящий (не на копиях клиента).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class RavenMarkRunner : MonoBehaviour
    {
        private struct Mark
        {
            public int Count;
            public float Expires;
        }

        private readonly Dictionary<Unit, Mark> marks = new Dictionary<Unit, Mark>();
        private readonly List<Unit> stale = new List<Unit>();
        private RavenMarkPassive def;
        private HeroAbilities abilities;
        private Unit unit;
        private int slot;
        private float nextCleanup;

        public void Bind(RavenMarkPassive passive, HeroAbilities owner, int abilitySlot)
        {
            def = passive;
            abilities = owner;
            slot = abilitySlot;
            unit = owner.GetComponent<Unit>();
        }

        private int Level => abilities != null && def != null && abilities[slot].Definition == def ? abilities[slot].Level : 0;

        private void OnEnable() => Unit.AnyDamaged += OnAnyDamaged;

        private void OnDisable()
        {
            Unit.AnyDamaged -= OnAnyDamaged;
            marks.Clear();
        }

        private void OnAnyDamaged(Unit target, DamageInfo info, float amount)
        {
            if (unit == null || info.Source != unit || !info.IsAttack || target == null || !target.IsAlive || target.IsStructure)
                return;
            if (!CombatMath.IsEnemy(unit.Team, target.Team) || Level <= 0)
                return;

            float now = Time.time;
            marks.TryGetValue(target, out Mark mark);
            if (mark.Expires < now)
                mark.Count = 0;
            mark.Count++;
            mark.Expires = now + def.markDuration;

            if (mark.Count >= def.hitsToDetonate)
            {
                marks.Remove(target);
                Detonate(target);
            }
            else
            {
                marks[target] = mark;
            }

            if (now >= nextCleanup)
                Cleanup(now);
        }

        /// <summary>Есть ли на цели метки (для способностей, которые их взрывают).</summary>
        public bool HasMarks(Unit target) =>
            target != null && marks.TryGetValue(target, out Mark m) && m.Count > 0 && m.Expires >= Time.time;

        /// <summary>Взорвать метки на цели досрочно (например, ультимейтом). Без меток — ничего.</summary>
        public bool DetonateIfMarked(Unit target)
        {
            if (!HasMarks(target) || Level <= 0)
                return false;
            marks.Remove(target);
            Detonate(target);
            return true;
        }

        private void Detonate(Unit target)
        {
            int level = Level;
            if (level <= 0 || target == null || !target.IsAlive)
                return;
            AbilityEffects.HitUnit(unit, target, CombatMath.ByLevel(def.bonusDamage, level), def.damageType, def.element,
                def.slow, CombatMath.ByLevel(def.slowDuration, level), def.detonateVfx);
        }

        private void Cleanup(float now)
        {
            nextCleanup = now + 2f;
            stale.Clear();
            foreach (KeyValuePair<Unit, Mark> pair in marks)
                if (pair.Key == null || !pair.Key.IsAlive || pair.Value.Expires < now)
                    stale.Add(pair.Key);
            for (int i = 0; i < stale.Count; i++)
                marks.Remove(stale[i]);
        }
    }
}
