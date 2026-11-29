using LastStand.Audio;
using LastStand.Core;
using UnityEngine;

namespace LastStand.Units
{
    /// <summary>
    /// Анимация юнита. Если у модели есть Animator (персонажи KayKit) — управляет им параметрами
    /// (скорость, атака, каст, прыжок, смерть). Иначе — процедурная анимация low-poly заглушек:
    /// шаги, замах оружием, каст, прыжок, смерть. Внешние вызовы одинаковы в обоих режимах.
    /// </summary>
    [RequireComponent(typeof(Unit))]
    [DisallowMultipleComponent]
    public sealed class UnitAnimator : MonoBehaviour
    {
        private static readonly int SpeedId = Animator.StringToHash("Speed");
        private static readonly int RunSpeedId = Animator.StringToHash("RunSpeed");
        private static readonly int AttackSpeedId = Animator.StringToHash("AttackSpeed");
        private static readonly int CastSpeedId = Animator.StringToHash("CastSpeed");
        private static readonly int AttackId = Animator.StringToHash("Attack");
        private static readonly int CastId = Animator.StringToHash("Cast");
        private static readonly int DeadId = Animator.StringToHash("Dead");
        private static readonly int AirId = Animator.StringToHash("Air");
        private static readonly int IdleState = Animator.StringToHash("Idle");

        [Tooltip("Корень визуальной модели (смещается и наклоняется).")]
        [SerializeField] private Transform model;
        [Tooltip("Шарнир оружия (вращается при атаке, только для заглушек).")]
        [SerializeField] private Transform weaponPivot;
        [SerializeField] private Vector3 swingAxis = Vector3.right;
        [SerializeField] private float swingBackAngle = -75f;
        [SerializeField] private float swingStrikeAngle = 55f;
        [SerializeField] private float bobAmplitude = 0.07f;
        [SerializeField] private float stepLength = 1.6f;
        [SerializeField] private float leanAngle = 6f;
        [SerializeField] private float deathSink = 1.4f;

        [Header("Персонаж с Animator")]
        [SerializeField] private Animator characterAnimator;
        [Tooltip("Секунда клипа атаки, когда оружие попадает: под неё подгоняется скорость клипа.")]
        [SerializeField] private float attackImpactTime = 0.45f;
        [SerializeField] private float castImpactTime = 0.35f;
        [Tooltip("Состояния аниматора для отдельных способностей (AbilityDefinition.castAnimation) и момент срабатывания в клипе, с.")]
        [SerializeField] private string[] castStateNames = new string[0];
        [SerializeField] private float[] castStateImpacts = new float[0];
        [Tooltip("Скорость движения, при которой клип бега не скользит, м/с.")]
        [SerializeField] private float runAnimSpeed = 5.5f;
        [Tooltip("Звук шагов (только герой игрока, чтобы не шуметь толпой крипов).")]
        [SerializeField] private bool footsteps;

        private Unit unit;
        private UnitMotor motor;
        private Vector3 modelBasePos;
        private Quaternion modelBaseRot;
        private Quaternion weaponBaseRot;

        private float walkPhase;
        private float lean;
        private float attackStart = -10f;
        private float attackWindup = 0.3f;
        private float castStart = -10f;
        private float castDuration = 0.3f;
        private float deathStart = -1f;
        private float airHeight;
        private float hitFlash;
        private float stepDistance;

        public Transform Model => model;
        public bool HasCharacterAnimator => characterAnimator != null;

        public void Configure(Transform modelRoot, Transform weapon)
        {
            model = modelRoot;
            weaponPivot = weapon;
            CacheBase();
        }

        private void Awake()
        {
            unit = GetComponent<Unit>();
            motor = GetComponent<UnitMotor>();
            CacheBase();
            if (characterAnimator != null)
                characterAnimator.applyRootMotion = false;
        }

        private void CacheBase()
        {
            if (model != null)
            {
                modelBasePos = model.localPosition;
                modelBaseRot = model.localRotation;
            }
            if (weaponPivot != null)
                weaponBaseRot = weaponPivot.localRotation;
        }

        private void OnEnable()
        {
            unit.Died += OnDied;
            unit.Revived += OnRevived;
            unit.Damaged += OnDamaged;
        }

        private void OnDisable()
        {
            unit.Died -= OnDied;
            unit.Revived -= OnRevived;
            unit.Damaged -= OnDamaged;
        }

        public void PlayAttack(float windup)
        {
            attackStart = Time.time;
            attackWindup = Mathf.Max(0.05f, windup);
            if (characterAnimator != null)
            {
                // Клип ускоряется/замедляется так, чтобы удар в анимации совпал с концом замаха.
                characterAnimator.SetFloat(AttackSpeedId, Mathf.Clamp(attackImpactTime / attackWindup, 0.5f, 4f));
                characterAnimator.SetTrigger(AttackId);
            }
        }

        public void CancelAttack()
        {
            attackStart = -10f;
            if (characterAnimator != null && unit.IsAlive)
            {
                characterAnimator.ResetTrigger(AttackId);
                characterAnimator.CrossFadeInFixedTime(IdleState, 0.1f);
            }
        }

        /// <summary>
        /// Анимация каста. animation — состояние аниматора конкретной способности (если есть у модели),
        /// иначе общий каст. Клип подгоняется так, чтобы его «пик» пришёлся на момент срабатывания.
        /// </summary>
        public void PlayCast(float duration, string animation = null)
        {
            castStart = Time.time;
            castDuration = Mathf.Max(0.15f, duration);
            if (characterAnimator == null)
                return;

            // Мгновенные способности (castPoint ≈ 0) не разгоняем до мельтешения: минимум ~0.35 с на жест.
            float window = Mathf.Max(duration, 0.35f);
            int index = string.IsNullOrEmpty(animation) ? -1 : System.Array.IndexOf(castStateNames, animation);
            int hash = index >= 0 ? Animator.StringToHash(animation) : 0;
            if (index >= 0 && characterAnimator.HasState(0, hash))
            {
                float impact = index < castStateImpacts.Length ? castStateImpacts[index] : castImpactTime;
                characterAnimator.SetFloat(CastSpeedId, Mathf.Clamp(impact / window, 0.8f, 3f));
                characterAnimator.CrossFadeInFixedTime(hash, 0.06f);
                return;
            }
            characterAnimator.SetFloat(CastSpeedId, Mathf.Clamp(castImpactTime / window, 0.8f, 3f));
            characterAnimator.SetTrigger(CastId);
        }

        public void SetAirHeight(float height)
        {
            airHeight = height;
            if (characterAnimator != null)
                characterAnimator.SetBool(AirId, height > 0.05f);
        }

        private void OnDied(Unit u, Unit killer)
        {
            deathStart = Time.time;
            if (characterAnimator != null)
                characterAnimator.SetBool(DeadId, true);
        }

        private void OnRevived(Unit u)
        {
            deathStart = -1f;
            attackStart = castStart = -10f;
            if (characterAnimator != null)
            {
                characterAnimator.Rebind();
                characterAnimator.SetBool(DeadId, false);
                characterAnimator.Update(0f);
            }
        }

        private void OnDamaged(Unit u, DamageInfo info, float amount)
        {
            if (amount > 0f) hitFlash = 1f;
        }

        private void LateUpdate()
        {
            if (model == null)
                return;

            float dt = Time.deltaTime;
            float speed = motor != null && unit.IsAlive ? CombatMath.Flat(motor.Velocity).magnitude : 0f;
            UpdateFootsteps(speed * dt);

            if (characterAnimator != null)
            {
                characterAnimator.SetFloat(SpeedId, speed);
                characterAnimator.SetFloat(RunSpeedId, Mathf.Clamp(speed / Mathf.Max(0.5f, runAnimSpeed), 0.6f, 1.8f));
                Vector3 p = modelBasePos + Vector3.up * airHeight;
                if (deathStart >= 0f)
                    p += Vector3.down * (deathSink * Mathf.Clamp01((Time.time - deathStart - 1.6f) / 1.6f));
                model.localPosition = p;
                return;
            }

            Vector3 pos = modelBasePos;
            Quaternion rot = modelBaseRot;

            if (deathStart >= 0f)
            {
                float t = Mathf.Clamp01((Time.time - deathStart) / 0.6f);
                float sink = Mathf.Clamp01((Time.time - deathStart - 1.2f) / 1.6f);
                rot = modelBaseRot * Quaternion.Euler(Mathf.SmoothStep(0f, 82f, t), 0f, 0f);
                pos += Vector3.down * (deathSink * sink) + Vector3.up * (0.25f * t);
                model.SetLocalPositionAndRotation(pos, rot);
                return;
            }

            // Ходьба: подпрыгивание и наклон вперёд по скорости.
            walkPhase += speed / Mathf.Max(0.1f, stepLength) * Mathf.PI * dt;
            float moving = Mathf.Clamp01(speed / Mathf.Max(0.1f, unit.MoveSpeed));
            pos.y += Mathf.Abs(Mathf.Sin(walkPhase)) * bobAmplitude * moving;
            lean = Mathf.Lerp(lean, leanAngle * moving, 1f - Mathf.Exp(-10f * dt));

            // Отдача от попадания.
            hitFlash = Mathf.Max(0f, hitFlash - dt * 6f);
            float flinch = hitFlash * hitFlash * 5f;

            // Каст: юнит вытягивается и чуть приподнимается.
            float castT = (Time.time - castStart) / (castDuration + 0.25f);
            float castPose = castT >= 0f && castT <= 1f ? Mathf.Sin(castT * Mathf.PI) : 0f;
            pos.y += castPose * 0.12f;

            pos.y += airHeight;
            rot = modelBaseRot * Quaternion.Euler(lean - flinch - castPose * 8f, 0f, 0f);
            model.SetLocalPositionAndRotation(pos, rot);

            if (weaponPivot != null)
                weaponPivot.localRotation = weaponBaseRot * Quaternion.AngleAxis(WeaponAngle() - castPose * 60f, swingAxis);
        }

        private void UpdateFootsteps(float moved)
        {
            if (!footsteps || airHeight > 0.05f)
                return;
            stepDistance += moved;
            if (stepDistance >= stepLength)
            {
                stepDistance = 0f;
                GameAudio.PlayFootstep(unit.Position);
            }
        }

        private float WeaponAngle()
        {
            float t = Time.time - attackStart;
            if (t < 0f)
                return 0f;
            if (t < attackWindup)
                return Mathf.Lerp(0f, swingBackAngle, Ease(t / attackWindup));
            t -= attackWindup;
            const float strike = 0.09f, recover = 0.28f;
            if (t < strike)
                return Mathf.Lerp(swingBackAngle, swingStrikeAngle, t / strike);
            t -= strike;
            if (t < recover)
                return Mathf.Lerp(swingStrikeAngle, 0f, Ease(t / recover));
            return 0f;
        }

        private static float Ease(float x) => 1f - (1f - x) * (1f - x);
    }
}
