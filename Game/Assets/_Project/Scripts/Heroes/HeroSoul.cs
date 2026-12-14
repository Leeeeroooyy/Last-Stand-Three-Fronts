using LastStand.Core;
using LastStand.Units;
using UnityEngine;

namespace LastStand.Heroes
{
    /// <summary>
    /// Душа погибшего героя (Путь души): юнит UnitKind.Soul без атаки. Создаёт SoulPath.CreateSoul.
    /// У сервера идёт по приказам владельца и проверяет святилища (SoulPath.Tick); исчезает, когда герой
    /// возродился. У клиента — копия: двигается по снимкам, только парит и светится.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Unit), typeof(UnitMotor))]
    public sealed class HeroSoul : MonoBehaviour
    {
        private const float BotThinkInterval = 0.5f;

        private Unit unit;
        private UnitMotor motor;
        private Unit owner;
        private Transform visual;
        private Renderer core;
        private Light glow;
        private float bobPhase;
        private float nextThink;
        private bool registered;

        /// <summary>Юнит души.</summary>
        public Unit Unit => unit;
        /// <summary>Герой, чья это душа.</summary>
        public Unit Owner => owner;
        public UnitMotor Motor => motor;

        internal void Setup(Unit hero, Transform visualRoot, Renderer coreRenderer, Light light)
        {
            owner = hero;
            visual = visualRoot;
            core = coreRenderer;
            glow = light;
        }

        private void Awake()
        {
            unit = GetComponent<Unit>();
            motor = GetComponent<UnitMotor>();
            bobPhase = Random.value * Mathf.PI * 2f;
        }

        private void OnEnable() => unit.Died += OnDied;
        private void OnDisable() => unit.Died -= OnDied;

        // Start, а не Awake: у клиента к этому моменту душа уже стала копией и получила серверный номер.
        private void Start()
        {
            registered = true;
            SoulPath.Register(this);
        }

        private void OnDestroy()
        {
            if (registered)
                SoulPath.Unregister(this);
        }

        private void Update()
        {
            if (visual != null)
            {
                bobPhase += Time.deltaTime * 2.4f;
                visual.localPosition = new Vector3(0f, 1.15f + Mathf.Sin(bobPhase) * 0.18f, 0f);
            }
            // Свет гаснет вместе с моделью, когда душу скрывает туман войны.
            if (glow != null && core != null)
                glow.enabled = !core.forceRenderingOff && unit.IsAlive;

            if (unit.IsReplica || !unit.IsAlive)
                return;
            if (owner == null || owner.IsAlive)
            {
                Dissolve();
                return;
            }
            SoulPath path = SoulPath.Instance;
            if (path != null)
                path.Tick(this);
        }

        internal bool ThinkDue()
        {
            if (Time.time < nextThink)
                return false;
            nextThink = Time.time + BotThinkInterval;
            return true;
        }

        public void MoveTo(Vector3 point)
        {
            if (unit.IsAlive)
                motor.MoveTo(point, 0.2f);
        }

        public void Stop() => motor.Stop();

        /// <summary>Душа исчезает без смерти (дошла до святилища или герой возродился).</summary>
        internal void Dissolve()
        {
            if (this == null || gameObject == null)
                return;
            enabled = false;
            Destroy(gameObject);
        }

        private void OnDied(Unit u, Unit killer)
        {
            if (visual != null)
                visual.gameObject.SetActive(false);
            SoulPath.NotifyKilled(this, killer);
        }
    }
}
