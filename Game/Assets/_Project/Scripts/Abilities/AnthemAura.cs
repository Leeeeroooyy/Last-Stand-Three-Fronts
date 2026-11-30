using System.Collections.Generic;
using LastStand.Core;
using UnityEngine;

namespace LastStand.Abilities
{
    /// <summary>
    /// Работающая аура ультимейта <see cref="AnthemAbility"/>: следует за героем, раз в tickInterval
    /// применяет эффект текущей стойки (<see cref="HeroStance"/>) к юнитам в радиусе.
    /// Стойка A — прибавка урона в % через <see cref="IUnitStatSource"/> (снимается при выходе из ауры,
    /// смене стойки и окончании), B — лечение/урон, C — короткие эффекты скорости, обновляемые каждый тик.
    /// Аура заканчивается по времени или со смертью героя. Добавляется на героя при первом применении.
    /// </summary>
    [RequireComponent(typeof(Unit))]
    [DisallowMultipleComponent]
    public sealed class AnthemAura : MonoBehaviour
    {
        /// <summary>Прибавка урона атаки в % (один объект на всех задетых юнитов одной стороны).</summary>
        private sealed class DamagePercentSource : IUnitStatSource
        {
            public float Percent;
            public void AddStats(ref UnitStatBonus bonus) => bonus.damagePercent += Percent;
        }

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        private readonly List<Unit> buffer = new List<Unit>(32);
        private readonly List<Unit> boostedAllies = new List<Unit>(8);
        private readonly List<Unit> weakenedEnemies = new List<Unit>(8);
        private readonly DamagePercentSource allySource = new DamagePercentSource();
        private readonly DamagePercentSource enemySource = new DamagePercentSource();

        private Unit unit;
        private HeroStance stance;
        private AnthemAbility ability;
        private int level;
        private float nextTick;
        private bool hasAppliedStance;
        private Stance appliedStance;
        private GameObject ring;
        private Renderer ringRenderer;
        private MaterialPropertyBlock block;

        /// <summary>Аура действует.</summary>
        public bool IsActive { get; private set; }

        /// <summary>Оставшееся время, с.</summary>
        public float Remaining { get; private set; }

        private void Awake()
        {
            unit = GetComponent<Unit>();
            stance = GetComponent<HeroStance>();
        }

        private void OnEnable() => unit.Died += OnDied;

        private void OnDisable()
        {
            unit.Died -= OnDied;
            End();
        }

        private void OnDied(Unit u, Unit killer) => End();

        /// <summary>Запустить (или перезапустить) ауру с параметрами способности и уровня.</summary>
        public void Begin(AnthemAbility definition, int abilityLevel)
        {
            End();
            if (definition == null || unit == null || !unit.IsAlive)
                return;
            ability = definition;
            level = abilityLevel;
            Remaining = ability.Duration(level);
            nextTick = 0f;
            hasAppliedStance = false;
            IsActive = Remaining > 0f;
            if (!IsActive)
                return;

            if (ability.ringVfx != null)
            {
                ring = VfxPool.Spawn(ability.ringVfx, transform.position + Vector3.up * 0.08f, Quaternion.identity, transform);
                if (ring != null)
                {
                    float d = ability.AreaRadius(level) * 2f;
                    ring.transform.localScale = new Vector3(d, 1f, d);
                    ringRenderer = ring.GetComponentInChildren<Renderer>();
                }
            }
        }

        /// <summary>Остановить ауру и снять все её эффекты.</summary>
        public void End()
        {
            ClearDamageSources();
            if (ring != null)
                VfxPool.Release(ring);
            ring = null;
            ringRenderer = null;
            IsActive = false;
            Remaining = 0f;
            ability = null;
        }

        private void Update()
        {
            if (!IsActive)
                return;
            if (unit == null || !unit.IsAlive || ability == null)
            {
                End();
                return;
            }

            float dt = Time.deltaTime;
            nextTick -= dt;
            if (nextTick <= 0f)
            {
                nextTick += ability.tickInterval;
                Tick();
            }

            Remaining -= dt;
            if (Remaining <= 0f)
                End();
        }

        private void Tick()
        {
            Stance current = stance != null ? stance.Current : Stance.Defense;
            if (!hasAppliedStance || current != appliedStance)
            {
                // Смена стойки: снимаем прибавку урона прошлой стойки, перекрашиваем кольцо.
                ClearDamageSources();
                appliedStance = current;
                hasAppliedStance = true;
                ApplyRingColor(current);
            }

            float radius = ability.AreaRadius(level);
            Vector3 center = unit.Position;
            QueryUnits(center, radius, TeamFilter.Allies);

            switch (current)
            {
                case Stance.Attack:
                    allySource.Percent = ability.DamagePercent(level);
                    enemySource.Percent = -ability.DamagePercent(level);
                    SyncSources(buffer, boostedAllies, allySource);
                    QueryUnits(center, radius, TeamFilter.Enemies);
                    SyncSources(buffer, weakenedEnemies, enemySource);
                    break;

                case Stance.Defense:
                {
                    float heal = ability.HealPerSecond(level) * ability.tickInterval;
                    for (int i = 0; i < buffer.Count; i++)
                        buffer[i].Heal(heal);
                    float damage = ability.DamagePerSecond(level) * ability.tickInterval;
                    QueryUnits(center, radius, TeamFilter.Enemies);
                    for (int i = 0; i < buffer.Count; i++)
                        AbilityEffects.HitUnit(unit, buffer[i], damage, ability.damageType, ability.element);
                    break;
                }

                default:
                {
                    StatusEffectData haste = ability.HasteFor(level);
                    for (int i = 0; i < buffer.Count; i++)
                        buffer[i].AddStatus(haste, unit);
                    StatusEffectData slow = ability.SlowFor(level);
                    QueryUnits(center, radius, TeamFilter.Enemies);
                    for (int i = 0; i < buffer.Count; i++)
                        buffer[i].AddStatus(slow, unit);
                    break;
                }
            }
        }

        private void QueryUnits(Vector3 center, float radius, TeamFilter filter) =>
            UnitRegistry.Query(center, radius, unit.Team, filter, buffer);

        /// <summary>Подключает источник к юнитам в ауре и снимает с тех, кто из неё вышел или погиб.</summary>
        private static void SyncSources(List<Unit> inside, List<Unit> tracked, IUnitStatSource source)
        {
            for (int i = tracked.Count - 1; i >= 0; i--)
            {
                Unit u = tracked[i];
                if (u != null && inside.Contains(u))
                    continue;
                if (u != null)
                    u.RemoveStatSource(source);
                tracked.RemoveAt(i);
            }
            for (int i = 0; i < inside.Count; i++)
            {
                Unit u = inside[i];
                if (tracked.Contains(u))
                    continue;
                u.AddStatSource(source);
                tracked.Add(u);
            }
        }

        private void ClearDamageSources()
        {
            Release(boostedAllies, allySource);
            Release(weakenedEnemies, enemySource);
        }

        private static void Release(List<Unit> tracked, IUnitStatSource source)
        {
            for (int i = 0; i < tracked.Count; i++)
                if (tracked[i] != null)
                    tracked[i].RemoveStatSource(source);
            tracked.Clear();
        }

        private void ApplyRingColor(Stance current)
        {
            if (ringRenderer == null)
                return;
            Color color = stance != null ? stance.ColorOf(current) : Color.white;
            block ??= new MaterialPropertyBlock();
            ringRenderer.GetPropertyBlock(block);
            block.SetColor(BaseColorId, color);
            ringRenderer.SetPropertyBlock(block);
        }
    }
}
