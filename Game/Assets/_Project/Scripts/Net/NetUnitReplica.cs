using LastStand.Units;
using UnityEngine;

namespace LastStand.Net
{
    /// <summary>
    /// Клиент: показывает движущийся юнит (герой, крип), которого ведёт сервер. Хранит последние снимки
    /// положения и рисует юнит с небольшой задержкой (интерполяция между двумя снимками), чтобы движение было
    /// плавным при 20 снимках в секунду и неровной доставке. Скорость передаётся в UnitMotor — по ней
    /// UnitAnimator включает бег.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(UnitMotor))]
    public sealed class NetUnitReplica : MonoBehaviour
    {
        /// <summary>На сколько секунд позади сервера рисуется герой (≈ два интервала снимков).</summary>
        private const float InterpolationDelay = 0.1f;
        /// <summary>Сколько можно «угадывать» движение вперёд, если снимки не приходят.</summary>
        private const float MaxExtrapolation = 0.25f;
        /// <summary>Скачок дальше этого (телепорт, возрождение) не сглаживается.</summary>
        private const float SnapDistance = 8f;
        /// <summary>Перерыв в снимках дольше этого (юнит был скрыт туманом) — новое положение ставится сразу.</summary>
        private const float MaxGap = 0.5f;

        private struct Sample
        {
            public float Time;
            public Vector3 Position;
            public float Yaw;
            public Vector3 Velocity;
        }

        private const int Capacity = 32;
        private readonly Sample[] samples = new Sample[Capacity];
        private int count;
        private UnitMotor motor;

        private void Awake() => motor = GetComponent<UnitMotor>();

        /// <summary>Новый снимок с сервера. snap — поставить сразу, без сглаживания.</summary>
        public void Push(float serverTime, Vector3 position, float yaw, Vector2 flatVelocity, bool snap)
        {
            var s = new Sample
            {
                Time = serverTime, Position = position, Yaw = yaw,
                Velocity = new Vector3(flatVelocity.x, 0f, flatVelocity.y)
            };
            if (snap)
            {
                count = 0;
                Apply(position, yaw, Vector3.zero);
            }
            else if (count > 0 && serverTime <= samples[count - 1].Time)
                return; // устаревший или повтор
            else if (count > 0 && ((position - samples[count - 1].Position).sqrMagnitude > SnapDistance * SnapDistance
                                   || serverTime - samples[count - 1].Time > MaxGap))
                count = 0; // скачок или долгий перерыв (юнит был в тумане) — без скольжения от старой точки

            if (count == Capacity)
            {
                System.Array.Copy(samples, 1, samples, 0, Capacity - 1);
                count--;
            }
            samples[count++] = s;
        }

        private void Update()
        {
            NetMatchSync sync = NetMatchSync.Instance;
            if (count == 0 || sync == null)
                return;

            float renderTime = sync.ServerNow - InterpolationDelay;

            // Отбрасываем снимки, которые уже не понадобятся (оставляем один до renderTime).
            int drop = 0;
            while (drop + 1 < count && samples[drop + 1].Time <= renderTime)
                drop++;
            if (drop > 0)
            {
                System.Array.Copy(samples, drop, samples, 0, count - drop);
                count -= drop;
            }

            Sample a = samples[0];
            if (count == 1 || renderTime <= a.Time)
            {
                // Новее данных нет: немного продолжаем движение по скорости, потом стоим.
                float ahead = Mathf.Clamp(renderTime - a.Time, 0f, MaxExtrapolation);
                Vector3 velocity = ahead < MaxExtrapolation ? a.Velocity : Vector3.zero;
                Apply(a.Position + a.Velocity * ahead, a.Yaw, velocity);
                return;
            }

            Sample b = samples[1];
            float t = Mathf.InverseLerp(a.Time, b.Time, renderTime);
            Apply(Vector3.Lerp(a.Position, b.Position, t), Mathf.LerpAngle(a.Yaw, b.Yaw, t),
                Vector3.Lerp(a.Velocity, b.Velocity, t));
        }

        private void Apply(Vector3 position, float yaw, Vector3 velocity)
        {
            if (motor != null)
                motor.ApplyRemoteState(position, Quaternion.Euler(0f, yaw, 0f), velocity);
            else
                transform.SetPositionAndRotation(position, Quaternion.Euler(0f, yaw, 0f));
        }
    }
}
