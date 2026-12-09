using System;
using LastStand.Abilities;
using LastStand.Audio;
using LastStand.Core;
using LastStand.Economy;
using LastStand.Map;
using LastStand.Match;
using LastStand.Units;
using UnityEngine;
using UnityEngine.AI;

namespace LastStand.Heroes
{
    /// <summary>
    /// Свиток телепортации (Town Portal Scroll) как в Dota 2: отдельный слот, свитки покупаются в лавке.
    /// Применение: выбрать точку — герой телепортируется к ближайшей союзной башне (или к фонтану).
    /// Перед этим 3 секунды «канал»: герой стоит, а у него и в точке прибытия видны эффекты — противник
    /// знает, куда идёт подкрепление. Любой новый приказ, оглушение или смерть прерывают канал
    /// (свиток в этом случае не тратится). После телепорта — перезарядка.
    /// </summary>
    [RequireComponent(typeof(Unit), typeof(HeroController), typeof(UnitMotor))]
    [DisallowMultipleComponent]
    public sealed class HeroTeleport : MonoBehaviour
    {
        private Unit unit;
        private HeroController controller;
        private UnitMotor motor;
        private EconomySettings settings;

        private float readyAt;
        private float channelStart;
        private float channelEnd;
        private Vector3 landing;
        private Quaternion landingRotation;
        private GameObject channelVfx;
        private GameObject destinationVfx;

        public int Charges { get; private set; }
        public int MaxCharges => settings != null ? Mathf.Max(1, settings.maxTeleportScrolls) : 3;
        public float Cooldown => settings != null ? settings.teleportCooldown : 80f;
        public float ChannelTime => settings != null ? settings.teleportChannel : 3f;
        public float CooldownRemaining => Mathf.Max(0f, readyAt - Time.time);
        public bool IsChanneling { get; private set; }
        public float ChannelProgress => IsChanneling ? Mathf.Clamp01((Time.time - channelStart) / Mathf.Max(0.01f, channelEnd - channelStart)) : 0f;
        /// <summary>Куда герой прибудет (во время канала).</summary>
        public Vector3 Destination => landing;
        /// <summary>Название точки прибытия для сообщений («башня», «фонтан»).</summary>
        public string DestinationName { get; private set; }

        /// <summary>Свитки или перезарядка изменились (для HUD).</summary>
        public event Action<HeroTeleport> Changed;
        /// <summary>Телепорт начался / завершился / прерван (для эффектов, звука, миникарты).</summary>
        public static event Action<HeroTeleport> Started;
        public static event Action<HeroTeleport> Arrived;
        public static event Action<HeroTeleport> Interrupted;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Started = null;
            Arrived = null;
            Interrupted = null;
        }

        private void Awake()
        {
            unit = GetComponent<Unit>();
            controller = GetComponent<HeroController>();
            motor = GetComponent<UnitMotor>();
        }

        private void OnEnable()
        {
            controller.OrderIssued += OnOrderIssued;
            unit.Died += OnDied;
        }

        private void OnDisable()
        {
            controller.OrderIssued -= OnOrderIssued;
            unit.Died -= OnDied;
            Cancel(false);
        }

        public void Initialize(EconomySettings economy)
        {
            settings = economy ?? new EconomySettings();
            Charges = Mathf.Clamp(settings.startingTeleportScrolls, 0, MaxCharges);
            readyAt = 0f;
            Changed?.Invoke(this);
        }

        // ---------- Свитки ----------

        /// <summary>Почему нельзя купить ещё свиток (null — можно).</summary>
        public string AddError() => Charges >= MaxCharges ? $"You can carry at most {MaxCharges} scrolls" : null;

        public void AddCharges(int count)
        {
            Charges = Mathf.Clamp(Charges + Mathf.Max(0, count), 0, MaxCharges);
            Changed?.Invoke(this);
        }

        /// <summary>Почему нельзя начать телепорт (null — можно).</summary>
        public string UseError()
        {
            if (!unit.IsAlive) return "Your hero is dead";
            if (IsChanneling) return "Already teleporting";
            if (Charges <= 0) return "No Town Portal Scrolls — buy one in the shop";
            if (CooldownRemaining > 0f) return $"Town Portal is on cooldown ({Mathf.CeilToInt(CooldownRemaining)} s)";
            if (unit.IsStunned) return "Can't teleport while stunned";
            if (unit.IsSilenced) return "Can't teleport while silenced";
            return null;
        }

        // ---------- Точки прибытия ----------

        /// <summary>
        /// Ближайшая к точке союзная башня (или фонтан, если он ближе / toFountain).
        /// Возвращает точку прибытия на NavMesh рядом с постройкой — со стороны своей базы.
        /// </summary>
        public bool TryFindDestination(Vector3 near, bool toFountain, out Vector3 point, out Vector3 anchor, out string name)
        {
            point = anchor = default;
            name = null;
            MatchManager match = MatchManager.Instance;
            Transform spawn = match != null ? match.GetHeroSpawn(unit.Team) : null;
            Vector3 basePoint = spawn != null ? spawn.position : unit.Position;

            Unit bestTower = null;
            float best = float.MaxValue;
            if (!toFountain)
            {
                var units = UnitRegistry.All;
                for (int i = 0; i < units.Count; i++)
                {
                    Unit u = units[i];
                    if (u == null || !u.IsAlive || u.Kind != UnitKind.Tower || u.Team != unit.Team)
                        continue;
                    float d = CombatMath.FlatDistance(near, u.Position);
                    if (d < best)
                    {
                        best = d;
                        bestTower = u;
                    }
                }
            }

            bool fountainCloser = spawn != null && CombatMath.FlatDistance(near, basePoint) < best;
            if (toFountain || bestTower == null || fountainCloser)
            {
                if (spawn == null)
                    return false;
                anchor = basePoint;
                point = OnNavMesh(basePoint);
                name = "the fountain";
                return true;
            }

            // У башни — на шаг в сторону своей базы, чтобы не появиться посреди вражеской волны.
            anchor = bestTower.Position;
            Vector3 toBase = CombatMath.Flat(basePoint - bestTower.Position);
            if (toBase.sqrMagnitude < 0.01f) toBase = Vector3.back;
            point = OnNavMesh(bestTower.Position + toBase.normalized * (bestTower.Radius + unit.Radius + 1.8f));
            name = "the tower";
            return true;
        }

        private static Vector3 OnNavMesh(Vector3 p) =>
            NavMesh.SamplePosition(p, out NavMeshHit hit, 6f, NavMesh.AllAreas) ? hit.position : p;

        // ---------- Канал ----------

        /// <summary>Начать телепорт к постройке, ближайшей к точке (toFountain — сразу на базу).</summary>
        public bool TryBegin(Vector3 near, bool toFountain, out string error)
        {
            error = UseError();
            if (error != null)
                return false;
            if (!TryFindDestination(near, toFountain, out Vector3 point, out Vector3 anchor, out string name))
            {
                error = "No place to teleport to";
                return false;
            }

            // Сначала остановить героя (это тоже приказ — до начала канала, чтобы он его не прервал).
            controller.IssueStop();
            landing = point;
            Vector3 face = CombatMath.Flat(anchor - point);
            landingRotation = face.sqrMagnitude > 0.01f ? Quaternion.LookRotation(-face) : transform.rotation;
            DestinationName = name;
            channelStart = Time.time;
            channelEnd = Time.time + ChannelTime;
            IsChanneling = true;
            controller.Channeling = true;

            if (settings.teleportChannelVfx != null)
                channelVfx = VfxPool.Spawn(settings.teleportChannelVfx, AbilityEffects.OnGround(unit.Position) + Vector3.up * 0.05f,
                    Quaternion.identity, transform);
            if (settings.teleportDestinationVfx != null)
                destinationVfx = VfxPool.Spawn(settings.teleportDestinationVfx, AbilityEffects.OnGround(landing) + Vector3.up * 0.05f,
                    Quaternion.identity);
            GameAudio.PlayCast(unit.Position);
            Started?.Invoke(this);
            Changed?.Invoke(this);
            return true;
        }

        /// <summary>Прервать канал (свиток не тратится).</summary>
        public void Cancel(bool notify = true)
        {
            if (!IsChanneling)
                return;
            IsChanneling = false;
            if (controller != null) controller.Channeling = false;
            ReleaseVfx();
            if (notify)
            {
                Interrupted?.Invoke(this);
                Changed?.Invoke(this);
            }
        }

        private void OnOrderIssued() => Cancel();

        private void OnDied(Unit u, Unit killer) => Cancel();

        private void Update()
        {
            if (!IsChanneling)
                return;
            if (!unit.IsAlive || unit.IsStunned || unit.IsSilenced)
            {
                Cancel();
                return;
            }
            if (Time.time < channelEnd)
                return;

            IsChanneling = false;
            controller.Channeling = false;
            ReleaseVfx();
            Charges = Mathf.Max(0, Charges - 1);
            readyAt = Time.time + Cooldown;

            motor.Teleport(landing, landingRotation);
            if (settings.teleportArriveVfx != null)
                VfxPool.Spawn(settings.teleportArriveVfx, AbilityEffects.OnGround(landing) + Vector3.up * 0.05f, Quaternion.identity);
            GameAudio.PlayCast(landing);
            Arrived?.Invoke(this);
            Changed?.Invoke(this);
        }

        // ---------- Сеть (клиент) ----------

        /// <summary>Клиент: свитки и перезарядка с сервера.</summary>
        public void ApplyNetworkState(int charges, float cooldownRemaining)
        {
            int c = Mathf.Clamp(charges, 0, MaxCharges);
            float ready = Time.time + Mathf.Max(0f, cooldownRemaining);
            bool changed = c != Charges || Mathf.Abs(ready - readyAt) > 0.5f;
            Charges = c;
            readyAt = ready;
            if (changed)
                Changed?.Invoke(this);
        }

        /// <summary>Клиент: сервер начал канал свитка — показываем его эффекты.</summary>
        public void PlayRemoteBegin(Vector3 destination, float channelTime)
        {
            ReleaseVfx();
            landing = destination;
            channelStart = Time.time;
            channelEnd = Time.time + Mathf.Max(0.05f, channelTime);
            IsChanneling = true;
            if (settings != null && settings.teleportChannelVfx != null)
                channelVfx = VfxPool.Spawn(settings.teleportChannelVfx, AbilityEffects.OnGround(unit.Position) + Vector3.up * 0.05f,
                    Quaternion.identity, transform);
            if (settings != null && settings.teleportDestinationVfx != null)
                destinationVfx = VfxPool.Spawn(settings.teleportDestinationVfx, AbilityEffects.OnGround(landing) + Vector3.up * 0.05f,
                    Quaternion.identity);
            GameAudio.PlayCast(unit.Position);
            Changed?.Invoke(this);
        }

        /// <summary>Клиент: канал закончился (arrived — герой перенёсся, иначе прерван).</summary>
        public void PlayRemoteEnd(bool arrived)
        {
            if (!IsChanneling && !arrived)
                return;
            IsChanneling = false;
            ReleaseVfx();
            if (arrived)
            {
                if (settings != null && settings.teleportArriveVfx != null)
                    VfxPool.Spawn(settings.teleportArriveVfx, AbilityEffects.OnGround(landing) + Vector3.up * 0.05f, Quaternion.identity);
                GameAudio.PlayCast(landing);
            }
            Changed?.Invoke(this);
        }

        private void ReleaseVfx()
        {
            if (channelVfx != null) VfxPool.Release(channelVfx);
            if (destinationVfx != null) VfxPool.Release(destinationVfx);
            channelVfx = destinationVfx = null;
        }
    }
}
