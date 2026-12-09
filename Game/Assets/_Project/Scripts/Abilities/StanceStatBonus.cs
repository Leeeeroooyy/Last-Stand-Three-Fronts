using LastStand.Core;
using UnityEngine;

namespace LastStand.Abilities
{
    /// <summary>
    /// Прибавки к характеристикам героя от текущей стойки (<see cref="HeroStance"/>): например, «клинок» даёт урон,
    /// «когти» — скорость атаки. Пересчитывает характеристики при смене стойки.
    /// </summary>
    [RequireComponent(typeof(HeroStance))]
    [DisallowMultipleComponent]
    public sealed class StanceStatBonus : MonoBehaviour, IUnitStatSource
    {
        [Tooltip("Прибавки в стойках A, B, C.")]
        [SerializeField] private UnitStatBonus[] bonusByStance = new UnitStatBonus[3];

        private HeroStance stance;
        private Unit unit;

        private void Awake()
        {
            stance = GetComponent<HeroStance>();
            unit = GetComponent<Unit>();
        }

        private void OnEnable()
        {
            if (stance != null) stance.Changed += OnStanceChanged;
            if (unit != null) unit.AddStatSource(this);
        }

        private void OnDisable()
        {
            if (stance != null) stance.Changed -= OnStanceChanged;
            if (unit != null) unit.RemoveStatSource(this);
        }

        private void OnStanceChanged(HeroStance _)
        {
            if (unit != null)
                unit.RefreshStats();
        }

        public void AddStats(ref UnitStatBonus bonus)
        {
            if (stance == null || bonusByStance == null)
                return;
            int i = (int)stance.Current;
            if (i >= 0 && i < bonusByStance.Length)
                bonus.Add(bonusByStance[i]);
        }

        /// <summary>Прибавка стойки (для подсказок).</summary>
        public UnitStatBonus BonusOf(Stance s)
        {
            int i = (int)s;
            return bonusByStance != null && i >= 0 && i < bonusByStance.Length ? bonusByStance[i] : default;
        }
    }
}
