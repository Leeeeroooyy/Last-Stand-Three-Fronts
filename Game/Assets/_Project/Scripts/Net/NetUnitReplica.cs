using LastStand.Core;
using LastStand.Heroes;
using LastStand.Units;
using UnityEngine;
using UnityEngine.AI;

namespace LastStand.Net
{
    /// <summary>
    /// Клиент: показывает движущийся юнит (герой, крип), которого ведёт сервер. Хранит последние снимки
    /// положения и рисует юнит с небольшой задержкой (интерполяция между двумя снимками), чтобы движение было
    /// плавным при 20 снимках в секунду и неровной доставке. Скорость передаётся в UnitMotor — по ней
    /// UnitAnimator включает бег.
    ///
    /// Свой герой клиента (<see cref="Predict"/>) рисуется без задержки: после приказа «идти» он сразу
    /// начинает путь по NavMesh со своей скоростью (предсказание), а положение сервера мягко подтягивает его,
    /// чтобы не разойтись. Нет приказа — следует за сервером как остальные, с плавным переходом.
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

        // ---------- Предсказание своего героя ----------

        /// <summary>Насколько вперёд по времени угадывается положение сервера при предсказании (не больше).</summary>
        private const float MaxPredictAhead = 0.45f;
        /// <summary>Расхождение с сервером больше этого — предсказание неверно (сервер не пустил), берём серверное.</summary>
        private const float MispredictDistance = 3f;

        /// <summary>Это свой герой клиента: двигать сразу по приказам, не дожидаясь сервера.</summary>
        public bool Predict { get; set; }

        private Unit unit;
        private HeroTeleport teleport;
        private NavMeshPath navPath;
        private Vector3[] corners;
        private int cornerIndex;
        private Vector3 shown;
        private float shownYaw;
        private bool hasShown;
        private float settleUntil;

        // Точка, где герой должен остановиться (конец пути или место приказа «стоп»). Пока сервер ещё идёт
        // к ней, герой клиента стоит на месте: иначе поправка по отстающему серверу тянет его назад.
        private Vector3 goal;
        private bool hasGoal;
        private float goalUntil;
        /// <summary>Сколько секунд самое большее ждать, пока сервер дойдёт до точки остановки.</summary>
        private const float MaxGoalWait = 1.5f;
        /// <summary>Скорость сервера ниже этой (м/с) — сервер стоит.</summary>
        private const float StoppedSpeed = 0.2f;

        private void Awake()
        {
            motor = GetComponent<UnitMotor>();
            unit = GetComponent<Unit>();
            teleport = GetComponent<HeroTeleport>();
        }

        /// <summary>Свой герой: игрок приказал идти — начинаем путь сразу.</summary>
        public void PredictMove(Vector3 point)
        {
            if (!Predict || !CanPredict())
            {
                ClearPrediction(false);
                return;
            }
            navPath ??= new NavMeshPath();
            Vector3 from = hasShown ? shown : transform.position;
            if (!NavMesh.SamplePosition(point, out NavMeshHit hit, 4f, NavMesh.AllAreas)
                || !NavMesh.CalculatePath(from, hit.position, NavMesh.AllAreas, navPath)
                || navPath.status == NavMeshPathStatus.PathInvalid || navPath.corners.Length < 2)
            {
                ClearPrediction(false);
                return;
            }
            corners = navPath.corners;
            cornerIndex = 1;
            goal = corners[corners.Length - 1];
            hasGoal = true;
            goalUntil = float.MaxValue;
        }

        /// <summary>Свой герой: приказ, исход которого знает только сервер (атака, способность) — следуем за ним.
        /// stopHere — «стоп»/«держать позицию»: остановиться сразу.</summary>
        public void ClearPrediction(bool stopHere)
        {
            bool was = corners != null;
            corners = null;
            hasGoal = false;
            if (was || stopHere)
                settleUntil = Time.time + SettleTime();
            if (stopHere && hasShown)
                HoldAt(shown); // остановились здесь — сервер дойдёт сюда же чуть позже
        }

        /// <summary>Дошли до конца пути: стоим, пока сервер не догонит (точка остановки остаётся).</summary>
        private void EndPath()
        {
            corners = null;
            settleUntil = Time.time + SettleTime();
            if (hasGoal)
                HoldAt(shown);
        }

        private void HoldAt(Vector3 point)
        {
            goal = point;
            hasGoal = true;
            goalUntil = Time.time + MaxGoalWait;
        }

        private static float FlatDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x, dz = a.z - b.z;
            return Mathf.Sqrt(dx * dx + dz * dz);
        }

        private bool CanPredict() =>
            unit != null && unit.IsAlive && !unit.IsStunned && !unit.IsRooted
            && (motor == null || !motor.IsDashing) && (teleport == null || !teleport.IsChanneling);

        private static float SettleTime()
        {
            NetMatchSync sync = NetMatchSync.Instance;
            return (sync != null ? sync.RoundTripTime : 0.1f) + 0.2f;
        }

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
                shown = position;
                shownYaw = yaw;
                hasShown = true;
                corners = null;
                hasGoal = false;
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

            if (Predict)
            {
                UpdatePredicted(sync);
                return;
            }
            Evaluate(sync, out Vector3 position, out float yaw, out Vector3 velocity);
            Apply(position, yaw, velocity);
        }

        /// <summary>Положение по снимкам с задержкой InterpolationDelay (интерполяция, немного экстраполяции).</summary>
        private void Evaluate(NetMatchSync sync, out Vector3 position, out float yaw, out Vector3 velocity)
        {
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
                velocity = ahead < MaxExtrapolation ? a.Velocity : Vector3.zero;
                position = a.Position + a.Velocity * ahead;
                yaw = a.Yaw;
                return;
            }

            Sample b = samples[1];
            float t = Mathf.InverseLerp(a.Time, b.Time, renderTime);
            position = Vector3.Lerp(a.Position, b.Position, t);
            yaw = Mathf.LerpAngle(a.Yaw, b.Yaw, t);
            velocity = Vector3.Lerp(a.Velocity, b.Velocity, t);
        }

        /// <summary>
        /// Свой герой. Идёт по предсказанному пути, а «где сервер будет, когда догонит» (последний снимок,
        /// продолженный по скорости на задержку связи) мягко поправляет его. После остановки — короткое
        /// ожидание сервера, потом обычное следование со сглаживанием.
        /// </summary>
        private void UpdatePredicted(NetMatchSync sync)
        {
            float dt = Time.deltaTime;
            Sample last = samples[count - 1];
            float ahead = Mathf.Clamp(sync.ServerNow - last.Time + sync.RoundTripTime, 0f, MaxPredictAhead);
            Vector3 extrapolated = last.Velocity * ahead;
            if (hasGoal)
            {
                // Угадывая положение сервера, не уводим его дальше точки остановки: сервер там встанет,
                // а «проскочивший» прогноз сначала тянет героя вперёд, потом назад.
                float limit = FlatDistance(last.Position, goal);
                float length = extrapolated.magnitude;
                if (length > limit)
                    extrapolated *= limit / length;
            }
            Vector3 server = last.Position + extrapolated;

            if (!hasShown || (server - shown).sqrMagnitude > SnapDistance * SnapDistance)
            {
                // Первый снимок, телепорт, возрождение — сразу на место.
                shown = server;
                shownYaw = last.Yaw;
                hasShown = true;
                corners = null;
                hasGoal = false;
            }

            Vector3 velocity;
            if (corners != null && CanPredict())
            {
                Vector3 before = shown;
                float step = unit.MoveSpeed * dt;
                while (step > 0f && cornerIndex < corners.Length)
                {
                    Vector3 to = corners[cornerIndex];
                    Vector3 delta = to - shown;
                    float dist = delta.magnitude;
                    if (dist <= step)
                    {
                        shown = to;
                        step -= dist;
                        cornerIndex++;
                    }
                    else
                    {
                        shown += delta / dist * step;
                        step = 0f;
                    }
                }
                Vector3 moved = shown - before;
                velocity = dt > 0f ? moved / dt : Vector3.zero;
                Vector3 flat = new Vector3(moved.x, 0f, moved.z);
                if (flat.sqrMagnitude > 1e-6f)
                    shownYaw = Mathf.MoveTowardsAngle(shownYaw, Quaternion.LookRotation(flat).eulerAngles.y, 900f * dt);
                // Мягкая поправка по серверу; сильно разошлись (сервер не пустил) — предсказание отменяется.
                shown = Vector3.Lerp(shown, server, 1f - Mathf.Exp(-2f * dt));
                if ((server - shown).sqrMagnitude > MispredictDistance * MispredictDistance)
                    ClearPrediction(false);
                else if (cornerIndex >= corners.Length)
                    EndPath(); // дошли — ждём, пока сервер догонит
            }
            else if (hasGoal && ServerStillComing(last))
            {
                // Остановились раньше сервера (он отстаёт на задержку связи), а он ещё идёт сюда — стоим.
                corners = null;
                velocity = Vector3.zero;
            }
            else
            {
                corners = null;
                bool serverStopped = last.Velocity.sqrMagnitude < StoppedSpeed * StoppedSpeed;
                if (hasGoal)
                {
                    // Сервер дошёл (или свернул) — дальше просто следуем за ним.
                    hasGoal = false;
                    settleUntil = 0f;
                }
                Vector3 target;
                float targetYaw;
                if (serverStopped)
                {
                    // Сервер стоит: берём его последнее положение без задержки интерполяции —
                    // в задержанной точке он ещё «идёт», и герой отъехал бы назад.
                    target = last.Position;
                    targetYaw = last.Yaw;
                    shown = Vector3.Lerp(shown, target, 1f - Mathf.Exp(-12f * dt));
                    velocity = Vector3.zero;
                }
                else if (Time.time < settleUntil)
                {
                    // Только что остановились: сервер ещё идёт к той же точке — не тянем героя назад.
                    target = server;
                    targetYaw = last.Velocity.sqrMagnitude > 0.04f ? last.Yaw : shownYaw;
                    Vector3 prev = shown;
                    shown = Vector3.Lerp(shown, target, 1f - Mathf.Exp(-3f * dt));
                    velocity = dt > 0f ? (shown - prev) / dt : Vector3.zero;
                    if (velocity.sqrMagnitude < 0.25f) velocity = Vector3.zero;
                }
                else
                {
                    Evaluate(sync, out target, out targetYaw, out Vector3 serverVelocity);
                    Vector3 prev = shown;
                    shown = Vector3.Lerp(shown, target, 1f - Mathf.Exp(-12f * dt));
                    velocity = serverVelocity.sqrMagnitude > 0.04f ? serverVelocity
                        : dt > 0f && (shown - prev).sqrMagnitude > 1e-4f ? (shown - prev) / dt : Vector3.zero;
                }
                shownYaw = Mathf.LerpAngle(shownYaw, targetYaw, 1f - Mathf.Exp(-14f * dt));
            }
            Apply(shown, shownYaw, velocity);
        }

        /// <summary>Сервер ещё идёт к точке остановки своего героя (и ждём не дольше MaxGoalWait).</summary>
        private bool ServerStillComing(in Sample last)
        {
            if (Time.time > goalUntil)
                return false;
            Vector3 v = last.Velocity;
            float speed = Mathf.Sqrt(v.x * v.x + v.z * v.z);
            if (speed < StoppedSpeed)
                return false;
            Vector3 toGoal = goal - last.Position;
            toGoal.y = 0f;
            float distance = toGoal.magnitude;
            if (distance < 0.15f)
                return false;
            // Идёт в сторону точки (а не, например, погнался за врагом).
            return v.x * toGoal.x + v.z * toGoal.z > 0.5f * speed * distance;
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
