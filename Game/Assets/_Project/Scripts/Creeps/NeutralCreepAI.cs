using LastStand.Core;
using LastStand.Units;
using UnityEngine;

namespace LastStand.Creeps
{
    /// <summary>
    /// Поведение нейтрального крипа: стоит в лагере и никого не трогает; после атаки весь лагерь
    /// бьёт обидчика, не уходя дальше радиуса привязки; потеряв цель — возвращается и полностью лечится.
    /// Строения (башни, казармы, древний) нейтралы не атакуют никогда, даже если получили от них урон.
    /// </summary>
    [RequireComponent(typeof(Unit), typeof(UnitMotor), typeof(UnitAttack))]
    [DisallowMultipleComponent]
    public sealed class NeutralCreepAI : MonoBehaviour
    {
        private Unit unit;
        private UnitMotor motor;
        private UnitAttack attack;
        private NeutralCamp camp;
        private Vector3 home;
        private Vector3 lookPoint;
        private Unit target;
        private bool returning;
        private float nextThink;
        private float holdUntil;

        public Unit Target => target;
        public bool IsReturning => returning;

        /// <summary>Не двигаться и не атаковать указанное время (замах способности, см. NeutralAbilities).</summary>
        public void Hold(float seconds) => holdUntil = Mathf.Max(holdUntil, Time.time + seconds);

        private void Awake()
        {
            unit = GetComponent<Unit>();
            motor = GetComponent<UnitMotor>();
            attack = GetComponent<UnitAttack>();
        }

        private void OnEnable() => unit.Damaged += OnDamaged;
        private void OnDisable() => unit.Damaged -= OnDamaged;

        public void Setup(NeutralCamp ownerCamp, Vector3 homePosition, Vector3 facePoint)
        {
            camp = ownerCamp;
            home = homePosition;
            lookPoint = facePoint;
            nextThink = Time.time + MatchRandom.Range(0f, 0.2f);
        }

        private void OnDamaged(Unit victim, DamageInfo info, float amount)
        {
            Unit source = info.Source;
            if (source == null || !source.IsAlive || source.IsStructure || !CombatMath.IsEnemy(unit.Team, source.Team))
                return;
            if (camp != null) camp.Aggro(source);
            else Aggro(source);
        }

        /// <summary>
        /// Атаковать обидчика (если цели нет). Вызывает лагерь — реагируют все его крипы.
        /// Строения игнорируются.
        /// </summary>
        public void Aggro(Unit attacker)
        {
            if (!unit.IsAlive || attacker == null || attacker.IsStructure)
                return;
            if (target != null && target.IsAlive)
                return;
            if (camp != null && !camp.WithinLeash(attacker.Position))
                return;
            target = attacker;
            returning = false;
        }

        private void Update()
        {
            if (!unit.IsAlive || Time.time < holdUntil)
                return;

            if (Time.time >= nextThink)
            {
                nextThink = Time.time + 0.2f;
                Think();
            }

            if (target != null)
            {
                AttackStatus status = attack.Tick(target);
                if (status == AttackStatus.OutOfRange)
                    motor.MoveTo(attack.ApproachPoint(target), 0.05f);
                else if (status == AttackStatus.NoTarget)
                {
                    // Цель погибла: следующая угроза рядом с лагерем, иначе — домой (без этого крип оставался на месте боя).
                    target = camp != null ? camp.FindThreat(unit) : null;
                    if (target == null)
                        returning = true;
                }
                return;
            }

            if (returning)
            {
                motor.MoveTo(home, 0.2f);
                if (CombatMath.FlatDistance(transform.position, home) <= 0.6f)
                {
                    returning = false;
                    motor.Stop();
                    motor.FaceTowards(lookPoint);
                    // Вернувшийся в лагерь крип полностью восстанавливается (нельзя добить «по частям»).
                    unit.Heal(unit.MaxHealth);
                    unit.RestoreMana(unit.MaxMana);
                }
            }
        }

        private void Think()
        {
            if (target == null)
                return;

            bool invalid = !target.IsAlive || target.IsInvulnerable || target.IsStructure ||
                           !CombatMath.IsEnemy(unit.Team, target.Team);
            bool leashed = camp != null &&
                           (!camp.WithinLeash(target.Position) || !camp.WithinLeash(transform.position, 2f));
            if (!invalid && !leashed)
                return;

            attack.Cancel();
            target = camp != null ? camp.FindThreat(unit) : null;
            if (target == null)
                returning = true;
        }
    }
}
