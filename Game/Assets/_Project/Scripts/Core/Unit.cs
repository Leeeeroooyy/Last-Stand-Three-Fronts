using System;
using System.Collections.Generic;
using LastStand.Map;
using UnityEngine;

namespace LastStand.Core
{
    /// <summary>
    /// Любой боевой юнит: герой, крип, башня, казарма, Ancient.
    /// Хранит здоровье, ману, эффекты и считает итоговые характеристики.
    /// Движение, атака и поведение — в отдельных компонентах (UnitMotor, UnitAttack, *AI, HeroController).
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-200)]
    public sealed class Unit : MonoBehaviour
    {
        /// <summary>Интервал тиков периодического урона, с (как в Dota: урон порциями, а не каждый кадр).</summary>
        public const float DamageTickInterval = 0.5f;

        [SerializeField] private string displayName = "Unit";
        [SerializeField] private UnitKind kind;
        [SerializeField] private TeamSide team = TeamSide.Dawn;
        [SerializeField] private UnitStats baseStats = new UnitStats();
        [Tooltip("Радиус тела, м (для дистанций атаки и выбора мышью).")]
        [SerializeField] private float radius = 0.5f;
        [Tooltip("Высота полоски здоровья над точкой опоры, м.")]
        [SerializeField] private float barHeight = 2.6f;
        [Tooltip("Точка попадания снарядов (если пусто — середина по высоте).")]
        [SerializeField] private Transform hitPoint;

        private readonly List<ActiveStatus> statuses = new List<ActiveStatus>();
        private readonly List<IUnitStatSource> statSources = new List<IUnitStatSource>(2);
        private float bonusMaxHealth;
        private float bonusMaxMana;
        // Сетевая копия: максимум здоровья и маны приходит с сервера (уровни, предметы, ауры считает сервер).
        private float netMaxHealth;
        private float netMaxMana;
        private int protectionLocks;
        private float health;
        private float mana;
        private bool initialized;
        private Bounds? modelBounds;

        // ---------- События ----------
        /// <summary>Юнит получил урон: (жертва, урон до защиты, итоговый урон).</summary>
        public event Action<Unit, DamageInfo, float> Damaged;
        public event Action<Unit, Unit> Died;
        public event Action<Unit> Revived;

        /// <summary>Глобальные события для систем, которым нужны все юниты (ИИ крипов, башни, UI).</summary>
        public static event Action<Unit, DamageInfo, float> AnyDamaged;
        public static event Action<Unit, Unit> AnyDied;
        /// <summary>Любой юнит возродился (герои) — сервер сообщает клиентам.</summary>
        public static event Action<Unit> AnyRevived;
        /// <summary>На юнит наложен эффект или обновлена его длительность (сервер сообщает клиентам).</summary>
        public static event Action<Unit, ActiveStatus> AnyStatusApplied;
        /// <summary>Эффект снят (истёк, снят способностью или при смерти).</summary>
        public static event Action<Unit, StatusEffectData> AnyStatusRemoved;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            AnyDamaged = null;
            AnyDied = null;
            AnyRevived = null;
            AnyStatusApplied = null;
            AnyStatusRemoved = null;
        }

        // ---------- Свойства ----------
        /// <summary>Номер юнита в матче (выдаёт UnitRegistry; 0 — ещё не зарегистрирован).</summary>
        public int Id { get; private set; }

        internal void AssignId(int id) => Id = id;

        /// <summary>
        /// Копия юнита, которого ведёт сервер (клиент в сетевой игре): урон и смерть здесь не считаются,
        /// положение и состояние приходят по сети.
        /// </summary>
        public bool IsReplica { get; private set; }

        /// <summary>Сделать юнита сетевой копией (см. <see cref="IsReplica"/>).</summary>
        public void SetReplica(bool value) => IsReplica = value;

        /// <summary>Сетевая копия: здоровье и мана с сервера.</summary>
        public void SetNetworkVitals(float health, float maxHealth, float mana, float maxMana)
        {
            if (!IsReplica)
                return;
            netMaxHealth = Mathf.Max(1f, maxHealth);
            netMaxMana = Mathf.Max(0f, maxMana);
            if (IsAlive)
            {
                this.health = Mathf.Clamp(health, 0f, netMaxHealth);
                this.mana = Mathf.Clamp(mana, 0f, netMaxMana);
            }
        }

        /// <summary>Сетевая копия: сервер сообщил о смерти (анимация, эффекты, события — как при обычной смерти).</summary>
        public void ApplyNetworkDeath(Unit killer)
        {
            if (IsReplica)
                Die(killer);
        }

        /// <summary>Сетевая копия: сервер сообщил о возрождении.</summary>
        public void ApplyNetworkRevive()
        {
            if (IsReplica && !IsAlive)
                Revive();
        }

        public string DisplayName => displayName;
        public UnitKind Kind => kind;
        public TeamSide Team => team;
        public UnitStats BaseStats => baseStats;
        public float Radius => radius;
        public float BarHeight => barHeight;
        public bool IsAlive { get; private set; } = true;
        public bool IsHero => kind == UnitKind.Hero;
        /// <summary>Душа погибшего героя (Путь души). Крипы, башни и нейтралы её не трогают — только герои.</summary>
        public bool IsSoul => kind == UnitKind.Soul;
        public bool IsStructure => kind == UnitKind.Tower || kind == UnitKind.Barracks || kind == UnitKind.Ancient;
        public Vector3 Position => transform.position;
        public Vector3 HitPosition => hitPoint != null ? hitPoint.position : transform.position + Vector3.up * Mathf.Min(barHeight * 0.5f, 2.5f);
        public IReadOnlyList<ActiveStatus> Statuses => statuses;

        /// <summary>
        /// Габариты модели в локальных координатах юнита (хитбокс для мыши). Меряются по мешам в позе покоя,
        /// после замены модели вызвать <see cref="RecalculateModelBounds"/>.
        /// </summary>
        public Bounds ModelBounds => modelBounds ??= UnitBounds.Measure(transform, radius, barHeight);

        public void RecalculateModelBounds() => modelBounds = UnitBounds.Measure(transform, radius, barHeight);

        public float Health => health;
        public float MaxHealth => IsReplica && netMaxHealth > 0f ? netMaxHealth : baseStats.maxHealth + bonusMaxHealth;
        public float Mana => mana;
        public float MaxMana => IsReplica && netMaxHealth > 0f ? netMaxMana : baseStats.maxMana + bonusMaxMana;
        public float HealthFraction => MaxHealth > 0f ? health / MaxHealth : 0f;
        public float ManaFraction => MaxMana > 0f ? mana / MaxMana : 0f;

        public UnitStates States { get; private set; }
        public bool IsStunned => (States & UnitStates.Stunned) != 0;
        public bool IsSilenced => (States & UnitStates.Silenced) != 0;
        public bool IsRooted => (States & UnitStates.Rooted) != 0;
        public bool IsDisarmed => (States & UnitStates.Disarmed) != 0;
        /// <summary>Неуязвимость: защита построек (StructureGuard) или эффект.</summary>
        public bool IsInvulnerable => protectionLocks > 0 || (States & UnitStates.Invulnerable) != 0;
        public bool IsTargetable => IsAlive && isActiveAndEnabled;

        // ---------- Итоговые характеристики ----------
        public float Armor { get; private set; }
        public float MoveSpeed { get; private set; }
        public float AttackSpeed { get; private set; }
        public float BonusDamage { get; private set; }
        /// <summary>Прибавка к урону атаки в % от источников (аура и т.п.); 0 — без изменений.</summary>
        public float DamagePercent { get; private set; }
        /// <summary>Множитель урона атаки: 1 + DamagePercent / 100 (не меньше 0).</summary>
        public float DamageMultiplier => Mathf.Max(0f, 1f + DamagePercent / 100f);
        public float HealthRegen { get; private set; }
        public float ManaRegen { get; private set; }
        /// <summary>Итоговая доля поглощаемого магического урона.</summary>
        public float MagicResist { get; private set; }
        public float AttackRange => baseStats.attackRange;
        public float AcquisitionRange => baseStats.acquisitionRange;
        public float AttackInterval => baseStats.baseAttackTime / (AttackSpeed / 100f);
        public float AttackWindup => baseStats.attackPoint / (AttackSpeed / 100f);
        public float AttackBackswing => baseStats.attackBackswing / (AttackSpeed / 100f);
        public float AverageDamage => ((baseStats.damageMin + baseStats.damageMax) * 0.5f + BonusDamage) * DamageMultiplier;

        // =====================================================================

        /// <summary>Настройка юнита при создании из кода (бутстрап матча, спавн крипов).</summary>
        public void Setup(string unitName, UnitKind unitKind, TeamSide side, UnitStats stats, float bodyRadius, float healthBarHeight)
        {
            displayName = unitName;
            kind = unitKind;
            team = side;
            baseStats = stats.Clone();
            radius = bodyRadius;
            barHeight = healthBarHeight;
            ResetVitals();
        }

        public void SetTeam(TeamSide side) => team = side;

        private void Awake()
        {
            if (!initialized)
                ResetVitals();
        }

        // Замер в позе покоя: у анимированной модели сначала применяется стойка Idle (иначе — T-поза).
        private void Start()
        {
            if (modelBounds.HasValue)
                return;
            var animator = GetComponentInChildren<Animator>();
            if (animator != null && animator.runtimeAnimatorController != null && animator.isActiveAndEnabled)
            {
                // Юнит может появиться за кадром, где отсечение анимации не обновляет кости.
                AnimatorCullingMode culling = animator.cullingMode;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;
                animator.Update(0f);
                animator.cullingMode = culling;
            }
            modelBounds = UnitBounds.Measure(transform, radius, barHeight);
        }

        private void OnEnable() => UnitRegistry.Register(this);
        private void OnDisable() => UnitRegistry.Unregister(this);

        private void ResetVitals()
        {
            initialized = true;
            IsAlive = true;
            ClearStatuses();
            health = MaxHealth;
            mana = MaxMana;
        }

        private void Update()
        {
            if (!IsAlive)
                return;

            float dt = Time.deltaTime;
            TickStatuses(dt);

            // Копия не регенерирует сама: здоровье и мана приходят с сервера.
            if (IsReplica)
                return;
            if (health < MaxHealth)
                health = Mathf.Min(MaxHealth, health + HealthRegen * dt);
            if (mana < MaxMana)
                mana = Mathf.Min(MaxMana, mana + ManaRegen * dt);
        }

        // ---------- Урон и лечение ----------

        /// <summary>Наносит урон с учётом брони/сопротивления. Возвращает фактический урон.</summary>
        public float ApplyDamage(DamageInfo info)
        {
            if (!IsAlive || IsInvulnerable || IsReplica || info.Amount <= 0f)
                return 0f;

            float amount = info.Amount;
            // Дождь и гроза ослабляют огонь.
            if (info.Element == Element.Fire)
                amount *= WeatherEffects.FireDamageMultiplier;
            switch (info.Type)
            {
                case DamageType.Physical:
                    amount *= CombatMath.ArmorMultiplier(Armor);
                    break;
                case DamageType.Magical:
                    amount *= 1f - MagicResist;
                    break;
            }

            amount = Mathf.Min(amount, health);
            health -= amount;
            Damaged?.Invoke(this, info, amount);
            AnyDamaged?.Invoke(this, info, amount);

            if (health <= 0.001f)
                Die(info.Source);
            return amount;
        }

        public void Heal(float amount)
        {
            if (IsAlive && amount > 0f)
                health = Mathf.Min(MaxHealth, health + amount);
        }

        public void RestoreMana(float amount)
        {
            if (IsAlive && amount > 0f)
                mana = Mathf.Min(MaxMana, mana + amount);
        }

        public bool TrySpendMana(float amount)
        {
            if (amount <= 0f)
                return true;
            if (mana + 0.001f < amount)
                return false;
            mana = Mathf.Max(0f, mana - amount);
            return true;
        }

        public void Kill(Unit killer = null)
        {
            if (!IsReplica)
                Die(killer);
        }

        private void Die(Unit killer)
        {
            if (!IsAlive)
                return;
            IsAlive = false;
            health = 0f;
            ClearStatuses();
            Died?.Invoke(this, killer);
            AnyDied?.Invoke(this, killer);
        }

        /// <summary>Возрождение (герои): полное здоровье и мана.</summary>
        public void Revive()
        {
            ResetVitals();
            Revived?.Invoke(this);
            AnyRevived?.Invoke(this);
        }

        // ---------- Защита построек ----------

        /// <summary>Включает/снимает неуязвимость от защиты построек (вызывает StructureGuard).</summary>
        public void SetProtected(bool value)
        {
            protectionLocks = value ? 1 : 0;
        }

        // ---------- Прибавки к характеристикам (уровень, предметы) ----------

        /// <summary>Подключить источник прибавок (уровень героя, инвентарь). Пересчитывает характеристики.</summary>
        public void AddStatSource(IUnitStatSource source)
        {
            if (source == null || statSources.Contains(source))
                return;
            statSources.Add(source);
            RecalculateStats();
        }

        public void RemoveStatSource(IUnitStatSource source)
        {
            if (statSources.Remove(source))
                RecalculateStats();
        }

        /// <summary>Пересчитать характеристики (источник прибавок изменился: новый уровень, куплен предмет).</summary>
        public void RefreshStats() => RecalculateStats();

        // ---------- Эффекты ----------

        public ActiveStatus AddStatus(StatusEffectData data, Unit source, float durationOverride = -1f)
        {
            if (data == null || !IsAlive)
                return null;
            float duration = durationOverride > 0f ? durationOverride : data.duration;
            if (duration <= 0f)
                return null;
            if (data.isDebuff && IsInvulnerable)
                return null;

            for (int i = 0; i < statuses.Count; i++)
            {
                ActiveStatus s = statuses[i];
                if (s.Data.id != data.id)
                    continue;
                s.Data = data;
                s.Source = source;
                s.Duration = Mathf.Max(s.Remaining, duration);
                s.Remaining = s.Duration;
                RecalculateStats();
                AnyStatusApplied?.Invoke(this, s);
                return s;
            }

            var status = new ActiveStatus
            {
                Data = data, Source = source, Remaining = duration, Duration = duration, NextTick = DamageTickInterval
            };
            if (data.attachedVfx != null)
            {
                Vector3 offset = Vector3.up * (barHeight * data.vfxHeight);
                status.Vfx = VfxPool.Spawn(data.attachedVfx, transform.position + offset, Quaternion.identity, transform);
            }
            statuses.Add(status);
            RecalculateStats();
            AnyStatusApplied?.Invoke(this, status);
            return status;
        }

        public bool HasStatus(string id)
        {
            for (int i = 0; i < statuses.Count; i++)
                if (statuses[i].Data.id == id)
                    return true;
            return false;
        }

        public void RemoveStatus(string id)
        {
            for (int i = statuses.Count - 1; i >= 0; i--)
                if (statuses[i].Data.id == id)
                    RemoveAt(i);
            RecalculateStats();
        }

        private void TickStatuses(float dt)
        {
            bool changed = false;
            for (int i = statuses.Count - 1; i >= 0; i--)
            {
                ActiveStatus s = statuses[i];
                bool expiring = s.Remaining <= dt;
                if (s.Data.damagePerSecond > 0f)
                {
                    // Урон копится и наносится тиками; остаток — в момент окончания эффекта.
                    s.PendingDamage += s.Data.damagePerSecond * Mathf.Min(dt, s.Remaining);
                    s.NextTick -= dt;
                    if (s.NextTick <= 0f || expiring)
                    {
                        float tick = s.PendingDamage;
                        s.PendingDamage = 0f;
                        s.NextTick += DamageTickInterval;
                        ApplyDamage(new DamageInfo(tick, s.Data.damageType, s.Source, false, s.Data.element));
                        if (!IsAlive)
                            return;
                        // Обработчики Damaged могли изменить список эффектов — тогда индекс неактуален.
                        if (i >= statuses.Count || statuses[i] != s)
                            continue;
                    }
                }

                s.Remaining -= dt;
                if (s.Remaining <= 0f)
                {
                    RemoveAt(i);
                    changed = true;
                }
            }

            if (changed)
                RecalculateStats();
        }

        private void RemoveAt(int index)
        {
            ActiveStatus s = statuses[index];
            if (s.Vfx != null)
                VfxPool.Release(s.Vfx);
            statuses.RemoveAt(index);
            AnyStatusRemoved?.Invoke(this, s.Data);
        }

        private void ClearStatuses()
        {
            for (int i = statuses.Count - 1; i >= 0; i--)
                RemoveAt(i);
            RecalculateStats();
        }

        private void RecalculateStats()
        {
            float armor = baseStats.armor;
            float speedPercent = 0f;
            float attackSpeed = baseStats.attackSpeed;
            float bonusDamage = 0f;
            float regen = baseStats.healthRegen;
            UnitStates states = UnitStates.None;
            float slowest = 0f;

            for (int i = 0; i < statuses.Count; i++)
            {
                StatusEffectData d = statuses[i].Data;
                armor += d.armorBonus;
                attackSpeed += d.attackSpeedBonus;
                bonusDamage += d.damageBonus;
                regen += d.healthRegenBonus;
                states |= d.states;
                // Замедления не складываются (как в Dota) — берётся сильнейшее; ускорения суммируются.
                if (d.moveSpeedPercent < 0f) slowest = Mathf.Min(slowest, d.moveSpeedPercent);
                else speedPercent += d.moveSpeedPercent;
            }

            var bonus = new UnitStatBonus();
            for (int i = 0; i < statSources.Count; i++)
                statSources[i].AddStats(ref bonus);

            // При росте максимума здоровье и мана сохраняют долю (как в Dota).
            float oldMaxHealth = MaxHealth;
            float oldMaxMana = MaxMana;
            bonusMaxHealth = bonus.maxHealth;
            bonusMaxMana = bonus.maxMana;
            if (IsAlive && initialized)
            {
                if (oldMaxHealth > 0f && !Mathf.Approximately(oldMaxHealth, MaxHealth))
                    health = Mathf.Clamp(health / oldMaxHealth * MaxHealth, 0.001f, MaxHealth);
                if (oldMaxMana > 0f && !Mathf.Approximately(oldMaxMana, MaxMana))
                    mana = Mathf.Clamp(mana / oldMaxMana * MaxMana, 0f, MaxMana);
                else if (oldMaxMana <= 0f)
                    mana = Mathf.Min(mana, MaxMana);
            }

            Armor = armor + bonus.armor;
            AttackSpeed = Mathf.Clamp(attackSpeed + bonus.attackSpeed, 20f, 700f);
            BonusDamage = bonusDamage + bonus.damage;
            DamagePercent = bonus.damagePercent;
            HealthRegen = regen + bonus.healthRegen;
            ManaRegen = baseStats.manaRegen + bonus.manaRegen;
            MagicResist = 1f - (1f - baseStats.magicResist) * (1f - Mathf.Clamp01(bonus.magicResist));
            States = states;
            // Погода (дождь) замедляет всех одинаково — отдельным слагаемым, не как «сильнейшее замедление».
            MoveSpeed = Mathf.Max(1f, baseStats.moveSpeed *
                (1f + (speedPercent + bonus.moveSpeedPercent + slowest + WeatherEffects.MoveSpeedPercent) / 100f));
        }

        /// <summary>Случайный урон атаки с учётом бонусов.</summary>
        public float RollAttackDamage() =>
            (MatchRandom.Range(baseStats.damageMin, baseStats.damageMax) + BonusDamage) * DamageMultiplier;

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(1f, 0.8f, 0.3f, 0.8f);
            Gizmos.DrawWireSphere(transform.position, radius);
            Gizmos.color = new Color(1f, 0.3f, 0.3f, 0.5f);
            Gizmos.DrawWireSphere(transform.position, radius + baseStats.attackRange);

            // Хитбокс для мыши.
            Bounds b = Application.isPlaying ? ModelBounds : UnitBounds.Measure(transform, radius, barHeight);
            Gizmos.color = new Color(0.4f, 0.9f, 1f, 0.8f);
            Gizmos.matrix = transform.localToWorldMatrix;
            Gizmos.DrawWireCube(b.center, b.size);
            Gizmos.matrix = Matrix4x4.identity;
        }
#endif
    }
}
