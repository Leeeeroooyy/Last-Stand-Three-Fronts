using LastStand.Core;
using UnityEngine;

namespace LastStand.Economy
{
    /// <summary>
    /// Монеты эффекта GoldDrop: сначала разлетаются фонтанчиком (гравитация системы частиц),
    /// затем притягиваются к герою и исчезают у него. Без коллайдеров и аллокаций — до 12 частиц.
    /// </summary>
    [RequireComponent(typeof(VfxLifetime))]
    public sealed class GoldCoinFlight : MonoBehaviour
    {
        [SerializeField] private ParticleSystem coins;
        [Tooltip("Сколько секунд монеты летят фонтаном, прежде чем потянуться к герою.")]
        [SerializeField] private float burstTime = 0.42f;
        [SerializeField] private float flySpeed = 24f;
        [Tooltip("Высота точки на герое, куда летят монеты, м.")]
        [SerializeField] private float targetHeight = 1.5f;

        private readonly ParticleSystem.Particle[] buffer = new ParticleSystem.Particle[16];
        private Transform target;
        private float age;

        public void Launch(Transform receiver, int count)
        {
            target = receiver;
            age = 0f;
            if (coins == null) return;
            coins.Clear(true);
            coins.Emit(Mathf.Clamp(count, 1, buffer.Length));
        }

        private void LateUpdate()
        {
            age += Time.deltaTime;
            if (coins == null || target == null || age < burstTime)
                return;

            int n = coins.GetParticles(buffer);
            if (n == 0) return;
            Vector3 dest = target.position + Vector3.up * targetHeight;
            float pull = 1f - Mathf.Exp(-10f * Time.deltaTime);
            float speed = flySpeed * Mathf.Min(1f, (age - burstTime) * 3f + 0.35f);
            for (int i = 0; i < n; i++)
            {
                ParticleSystem.Particle p = buffer[i];
                Vector3 to = dest - p.position;
                float d = to.magnitude;
                if (d < 0.5f)
                    p.remainingLifetime = 0f;
                else
                    p.velocity = Vector3.Lerp(p.velocity, to / d * speed, pull);
                buffer[i] = p;
            }
            coins.SetParticles(buffer, n);
        }
    }
}
