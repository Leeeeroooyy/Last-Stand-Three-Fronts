using LastStand.Core;
using LastStand.Map;
using LastStand.Units;
using UnityEngine;

namespace LastStand.Creeps
{
    /// <summary>
    /// Поведение крипа: идёт по своей линии, дерётся с врагами рядом, не уходит далеко от линии.
    ///
    /// Выбор цели как в Dota 2: сначала вражеские крипы (и другие не-герои), потом постройки, героев —
    /// только если рядом больше некого бить. Если вражеский герой приказал атаковать нашего героя или ударил его,
    /// крипы рядом с агрессором на несколько секунд переключаются на него («агр»), а потом снова выбирают цель
    /// по обычному приоритету и возвращаются к драке с крипами.
    /// </summary>
    [RequireComponent(typeof(Unit), typeof(UnitMotor), typeof(UnitAttack))]
    [DisallowMultipleComponent]
    public sealed class CreepAI : MonoBehaviour
    {
        [Tooltip("Насколько далеко от линии крип может преследовать цель, м.")]
        [SerializeField] private float leashDistance = 10f;
        [Tooltip("Радиус вокруг героя-агрессора, в котором крипы реагируют на его нападение на нашего героя, м.")]
        [SerializeField] private float heroAggroRadius = 7f;
        [Tooltip("Сколько секунд крипы держат агр на герое (в Dota — 2,3 с).")]
        [SerializeField] private float heroAggroDuration = 2.3f;
        [SerializeField] private float waypointReach = 2.5f;

        private Unit unit;
        private UnitMotor motor;
        private UnitAttack attack;

        private LanePath lane;
        private int waypoint;
        private Unit target;
        private float nextThink;
        private float forcedUntil;
        private Vector3 laneAnchor;

        public LanePath Lane => lane;
        public Unit Target => target;
        /// <summary>Крип сейчас держит агр на герое (для тестов и отладки).</summary>
        public bool IsAggroed => target != null && Time.time < forcedUntil;

        private void Awake()
        {
            unit = GetComponent<Unit>();
            motor = GetComponent<UnitMotor>();
            attack = GetComponent<UnitAttack>();
        }

        private void OnEnable()
        {
            Unit.AnyDamaged += OnAnyDamaged;
            HeroAggro.Triggered += OnHeroAggression;
        }

        private void OnDisable()
        {
            Unit.AnyDamaged -= OnAnyDamaged;
            HeroAggro.Triggered -= OnHeroAggression;
        }

        /// <summary>Назначить линию. Крип начинает с ближайшей точки маршрута впереди.</summary>
        public void AssignLane(LanePath path)
        {
            lane = path;
            waypoint = 0;
            if (lane == null || lane.Count == 0)
                return;

            float best = float.MaxValue;
            for (int i = 0; i < lane.Count; i++)
            {
                float d = CombatMath.FlatDistance(transform.position, lane.GetPoint(i, unit.Team));
                if (d < best)
                {
                    best = d;
                    waypoint = i;
                }
            }
            if (best < waypointReach && waypoint < lane.Count - 1)
                waypoint++;
            laneAnchor = lane.GetPoint(waypoint, unit.Team);
            nextThink = Time.time + MatchRandom.Range(0f, 0.2f);
        }

        private void Update()
        {
            if (!unit.IsAlive || lane == null)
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
                    target = null;
                return;
            }

            FollowLane();
        }

        // ---------- Выбор цели ----------

        /// <summary>Приоритет цели: 2 — крипы и прочие юниты, 1 — постройки, 0 — герои.</summary>
        private static int Priority(Unit u) => u.IsHero ? 0 : u.IsStructure ? 1 : 2;

        private void Think()
        {
            bool forced = Time.time < forcedUntil;
            if (target != null)
            {
                bool invalid = !target.IsAlive || target.IsInvulnerable;
                bool strayed = CombatMath.FlatDistance(transform.position, laneAnchor) > leashDistance;
                bool tooFar = CombatMath.EdgeDistance(unit, target) > unit.AcquisitionRange * 1.5f;
                if (invalid || (!forced && (strayed || tooFar)))
                    DropTarget();
            }

            if (forced)
                return;

            // Без агра герой — цель «на безрыбье»: как только рядом появляется крип или постройка, переключаемся.
            Unit best = FindBestTarget();
            if (target == null || (best != null && Priority(best) > Priority(target)))
            {
                if (target != null && best != target)
                    attack.Cancel();
                target = best;
            }
        }

        private Unit FindBestTarget()
        {
            Unit best = null;
            int bestPriority = -1;
            float bestDistance = float.MaxValue;
            var units = UnitRegistry.All;
            float range = unit.AcquisitionRange;
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u == null || u == unit || !u.IsAlive || u.IsInvulnerable || u.IsSoul || !CombatMath.IsEnemy(unit.Team, u.Team))
                    continue;
                float d = CombatMath.FlatDistance(transform.position, u.Position) - u.Radius;
                if (d > range)
                    continue;
                int p = Priority(u);
                if (p > bestPriority || (p == bestPriority && d < bestDistance))
                {
                    best = u;
                    bestPriority = p;
                    bestDistance = d;
                }
            }
            return best;
        }

        private void DropTarget()
        {
            target = null;
            attack.Cancel();
        }

        // ---------- Агр на героя ----------

        private void OnAnyDamaged(Unit victim, DamageInfo info, float amount)
        {
            // Удар атакой по нашему герою от вражеского героя — то же, что приказ атаковать.
            if (!info.IsAttack || info.Source == null || victim == null)
                return;
            if (victim.IsHero && info.Source.IsHero && victim.Team == unit.Team)
                OnHeroAggression(info.Source, victim);
        }

        private void OnHeroAggression(Unit attacker, Unit victim)
        {
            if (!unit.IsAlive || attacker == null || !attacker.IsAlive || attacker.IsInvulnerable)
                return;
            if (victim.Team != unit.Team || !CombatMath.IsEnemy(unit.Team, attacker.Team))
                return;
            // Реагируют крипы рядом с агрессором (в Dota — 500 единиц) и только если могут до него дотянуться.
            if (CombatMath.FlatDistance(transform.position, attacker.Position) > heroAggroRadius)
                return;
            if (CombatMath.EdgeDistance(unit, attacker) > unit.AcquisitionRange)
                return;

            if (target != attacker)
                attack.Cancel();
            target = attacker;
            forcedUntil = Time.time + heroAggroDuration;
        }

        // ---------- Линия ----------

        private void FollowLane()
        {
            Vector3 point = lane.GetPoint(waypoint, unit.Team);
            if (CombatMath.FlatDistance(transform.position, point) <= waypointReach && waypoint < lane.Count - 1)
            {
                waypoint++;
                point = lane.GetPoint(waypoint, unit.Team);
            }
            laneAnchor = ClosestOnSegment(waypoint);
            motor.MoveTo(point, 0.5f);
        }

        private Vector3 ClosestOnSegment(int index)
        {
            Vector3 b = lane.GetPoint(index, unit.Team);
            if (index == 0)
                return b;
            Vector3 a = lane.GetPoint(index - 1, unit.Team);
            Vector3 ab = CombatMath.Flat(b - a);
            float t = ab.sqrMagnitude > 0.001f ? Mathf.Clamp01(Vector3.Dot(CombatMath.Flat(transform.position - a), ab) / ab.sqrMagnitude) : 1f;
            return a + ab * t;
        }
    }
}
