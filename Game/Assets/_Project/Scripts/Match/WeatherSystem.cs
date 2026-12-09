using System;
using System.Collections.Generic;
using LastStand.Audio;
using LastStand.Core;
using UnityEngine;

namespace LastStand.Match
{
    /// <summary>
    /// Погода матча: расписание смен, предупреждение, применение игровых эффектов (WeatherEffects) и молнии грозы.
    /// Визуал и звук — WeatherVisuals и HUD, они подписываются на события.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class WeatherSystem : MonoBehaviour
    {
        public static WeatherSystem Instance { get; private set; }

        /// <summary>Скоро смена погоды: следующая погода и секунды до неё.</summary>
        public static event Action<WeatherKind, float> WarningIssued;
        /// <summary>Погода сменилась.</summary>
        public static event Action<WeatherKind> Changed;
        /// <summary>Молния: метка в точке, удар через delay секунд.</summary>
        public static event Action<Vector3, float> LightningMarked;
        /// <summary>Молния ударила в точку.</summary>
        public static event Action<Vector3> LightningStruck;

        private readonly List<Vector2> trees = new List<Vector2>(512);
        private readonly Dictionary<Vector2Int, List<Vector2>> treeCells = new Dictionary<Vector2Int, List<Vector2>>();
        private readonly List<Unit> buffer = new List<Unit>(16);
        private const float CellSize = 6f;

        private WeatherSettings settings;
        private float nextChangeTime;
        private bool warned;
        private float nextLightning;
        private bool replica;
        private readonly List<(Vector3 point, float at, GameObject marker)> pendingStrikes = new List<(Vector3, float, GameObject)>();

        public WeatherKind Current { get; private set; } = WeatherKind.Clear;
        public WeatherKind Next { get; private set; } = WeatherKind.Clear;
        public bool Enabled => settings != null && settings.enabled;
        public WeatherSettings Settings => settings;
        public float TransitionTime => settings != null ? settings.transitionTime : 6f;

        /// <summary>Секунды до смены погоды (по времени матча).</summary>
        public float SecondsToChange
        {
            get
            {
                MatchManager match = MatchManager.Instance;
                return match != null ? Mathf.Max(0f, nextChangeTime - match.MatchTime) : 0f;
            }
        }

        /// <summary>Время матча следующей смены погоды.</summary>
        public float NextChangeTime => nextChangeTime;

        /// <summary>Клиент сетевой игры: погоду решает сервер, здесь только её показ.</summary>
        public bool IsReplica => replica;

        /// <summary>Предупреждение уже объявлено, смена близко.</summary>
        public bool IsWarning => warned;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
            WarningIssued = null;
            Changed = null;
            LightningMarked = null;
            LightningStruck = null;
        }

        public void Initialize(WeatherSettings weather)
        {
            settings = weather;
            Instance = this;
            WeatherEffects.Reset();
            Current = WeatherKind.Clear;
            if (settings == null || !settings.enabled)
            {
                enabled = false;
                return;
            }
            nextChangeTime = settings.firstChangeTime;
            Next = PickNext(Current);
            CollectTrees();
        }

        /// <summary>
        /// Клиент сетевой игры: погода не выбирается и молнии не наносят урон здесь — всё это присылает
        /// сервер (<see cref="ApplyRemoteState"/>, <see cref="ApplyRemoteWarning"/>, <see cref="PlayRemoteLightning"/>).
        /// </summary>
        public void InitializeReplica(WeatherSettings weather)
        {
            settings = weather;
            Instance = this;
            replica = true;
            WeatherEffects.Reset();
            Current = WeatherKind.Clear;
            Next = WeatherKind.Clear;
            nextChangeTime = settings != null ? settings.firstChangeTime : 0f;
            if (settings == null || !settings.enabled)
                enabled = false;
        }

        /// <summary>Клиент: текущая и следующая погода, время смены (время матча).</summary>
        public void ApplyRemoteState(WeatherKind current, WeatherKind next, float changeAt)
        {
            if (!replica || settings == null)
                return;
            nextChangeTime = changeAt;
            Next = next;
            if (current != Current)
            {
                warned = false;
                Apply(current);
            }
        }

        /// <summary>Клиент: объявлено предупреждение о смене погоды.</summary>
        public void ApplyRemoteWarning(WeatherKind next, float changeAt)
        {
            if (!replica || settings == null)
                return;
            Next = next;
            nextChangeTime = changeAt;
            warned = true;
            MatchManager match = MatchManager.Instance;
            WarningIssued?.Invoke(next, match != null ? Mathf.Max(0f, changeAt - match.MatchTime) : 0f);
        }

        /// <summary>Клиент: отметка будущего удара молнии (удар покажется через delay).</summary>
        public void PlayRemoteLightning(Vector3 point, float delay)
        {
            if (!replica || settings == null)
                return;
            GameObject marker = settings.lightningTelegraphVfx != null
                ? VfxPool.Spawn(settings.lightningTelegraphVfx, point + Vector3.up * 0.06f, Quaternion.identity, settings.lightningRadius)
                : null;
            pendingStrikes.Add((point, Time.time + delay, marker));
            LightningMarked?.Invoke(point, delay);
        }

        private void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
            foreach (var s in pendingStrikes)
                if (s.marker != null) VfxPool.Release(s.marker);
            pendingStrikes.Clear();
            WeatherEffects.Reset();
        }

        private void Update()
        {
            MatchManager match = MatchManager.Instance;
            if (settings == null || match == null)
                return;
            if (replica)
            {
                // Только отложенные удары молний: эффект и звук (урон по копиям не проходит).
                UpdatePendingStrikes();
                return;
            }
            if (match.Phase == MatchPhase.Ended)
            {
                if (Current != WeatherKind.Clear) Apply(WeatherKind.Clear);
                enabled = false;
                return;
            }
            if (match.Phase != MatchPhase.Playing)
                return;

            float t = match.MatchTime;
            if (!warned && t >= nextChangeTime - settings.warningTime)
            {
                warned = true;
                WarningIssued?.Invoke(Next, Mathf.Max(0f, nextChangeTime - t));
            }
            if (t >= nextChangeTime)
            {
                Apply(Next);
                nextChangeTime += Mathf.Max(30f, settings.changeInterval);
                Next = PickNext(Current);
                warned = false;
            }

            UpdateLightning();
        }

        // ---------- Смена погоды ----------

        /// <summary>Сменить погоду сейчас (отладка: F11). Следующая смена — через полный интервал.</summary>
        public void Force(WeatherKind kind)
        {
            MatchManager match = MatchManager.Instance;
            Apply(kind);
            if (match != null && settings != null)
                nextChangeTime = match.MatchTime + settings.changeInterval;
            Next = PickNext(Current);
            warned = false;
        }

        /// <summary>Перемотать к предупреждению о следующей погоде (отладка и тесты).</summary>
        public void SkipToWarning(WeatherKind next)
        {
            MatchManager match = MatchManager.Instance;
            if (match == null || settings == null) return;
            Next = next;
            warned = false;
            nextChangeTime = match.MatchTime + settings.warningTime;
        }

        private void Apply(WeatherKind kind)
        {
            Current = kind;
            switch (kind)
            {
                case WeatherKind.Rain:
                    WeatherEffects.Set(kind, settings.rainMoveSpeedPercent, settings.rainFireMultiplier, 1f);
                    break;
                case WeatherKind.Storm:
                    WeatherEffects.Set(kind, settings.rainMoveSpeedPercent, settings.rainFireMultiplier, 1f);
                    nextLightning = Time.time + MatchRandom.Range(2f, 4f);
                    break;
                case WeatherKind.Fog:
                    WeatherEffects.Set(kind, 0f, 1f, settings.fogVisionMultiplier);
                    break;
                default:
                    WeatherEffects.Set(WeatherKind.Clear, 0f, 1f, 1f);
                    break;
            }
            Changed?.Invoke(kind);
        }

        private WeatherKind PickNext(WeatherKind current)
        {
            float total = 0f;
            for (int i = 0; i < 4; i++)
                if (i != (int)current) total += settings.Weight((WeatherKind)i);
            float r = MatchRandom.Value * total;
            for (int i = 0; i < 4; i++)
            {
                if (i == (int)current) continue;
                r -= settings.Weight((WeatherKind)i);
                if (r <= 0f) return (WeatherKind)i;
            }
            return current == WeatherKind.Rain ? WeatherKind.Fog : WeatherKind.Rain;
        }

        // ---------- Молнии ----------

        private void UpdatePendingStrikes()
        {
            for (int i = pendingStrikes.Count - 1; i >= 0; i--)
            {
                var s = pendingStrikes[i];
                if (Time.time < s.at) continue;
                pendingStrikes.RemoveAt(i);
                if (s.marker != null) VfxPool.Release(s.marker);
                Strike(s.point);
            }
        }

        private void UpdateLightning()
        {
            UpdatePendingStrikes();

            if (Current != WeatherKind.Storm || Time.time < nextLightning)
                return;
            nextLightning = Time.time + MatchRandom.Range(settings.lightningIntervalMin, settings.lightningIntervalMax);

            Unit target = PickLightningTarget();
            if (target == null)
                return;
            Vector3 point = target.Position;
            GameObject marker = settings.lightningTelegraphVfx != null
                ? VfxPool.Spawn(settings.lightningTelegraphVfx, point + Vector3.up * 0.06f, Quaternion.identity, settings.lightningRadius)
                : null;
            pendingStrikes.Add((point, Time.time + settings.lightningWarning, marker));
            LightningMarked?.Invoke(point, settings.lightningWarning);
        }

        private Unit PickLightningTarget()
        {
            Unit chosen = null;
            int seen = 0;
            var units = UnitRegistry.All;
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u == null || !u.IsHero || !u.IsAlive || u.IsInvulnerable || !IsOpenGround(u.Position))
                    continue;
                // Равновероятный выбор среди подходящих (reservoir sampling).
                seen++;
                if (MatchRandom.Range(0, seen) == 0)
                    chosen = u;
            }
            return chosen;
        }

        private void Strike(Vector3 point)
        {
            UnitRegistry.Query(point, settings.lightningRadius, LastStand.Map.TeamSide.Neutral, TeamFilter.All, buffer);
            for (int i = 0; i < buffer.Count; i++)
            {
                Unit u = buffer[i];
                if (u == null || !u.IsAlive || u.IsStructure)
                    continue;
                u.ApplyDamage(new DamageInfo(settings.lightningDamage, DamageType.Magical, null, false, Element.Lightning));
            }
            if (settings.lightningStrikeVfx != null)
                VfxPool.Spawn(settings.lightningStrikeVfx, point, Quaternion.identity);
            if (settings.thunder != null && settings.thunder.Length > 0)
                GameAudio.PlayEffect2D(settings.thunder, 0.9f);
            LightningStruck?.Invoke(point);
        }

        // ---------- Открытая местность ----------

        /// <summary>Нет деревьев ближе openGroundRadius — молния может ударить.</summary>
        public bool IsOpenGround(Vector3 position)
        {
            float r = settings != null ? settings.openGroundRadius : 4.5f;
            var p = new Vector2(position.x, position.z);
            int cx = Mathf.FloorToInt(p.x / CellSize), cy = Mathf.FloorToInt(p.y / CellSize);
            int reach = Mathf.CeilToInt(r / CellSize);
            float r2 = r * r;
            for (int x = cx - reach; x <= cx + reach; x++)
            for (int y = cy - reach; y <= cy + reach; y++)
            {
                if (!treeCells.TryGetValue(new Vector2Int(x, y), out List<Vector2> list))
                    continue;
                foreach (Vector2 t in list)
                    if ((t - p).sqrMagnitude < r2)
                        return false;
            }
            return true;
        }

        private void CollectTrees()
        {
            trees.Clear();
            treeCells.Clear();
            // Генератор карты кладёт деревья в группы «Trees» (лес и опушки).
            foreach (Transform root in FindObjectsByType<Transform>())
            {
                if (root.name != "Trees")
                    continue;
                for (int i = 0; i < root.childCount; i++)
                {
                    Vector3 w = root.GetChild(i).position;
                    var p = new Vector2(w.x, w.z);
                    trees.Add(p);
                    var cell = new Vector2Int(Mathf.FloorToInt(p.x / CellSize), Mathf.FloorToInt(p.y / CellSize));
                    if (!treeCells.TryGetValue(cell, out List<Vector2> list))
                        treeCells[cell] = list = new List<Vector2>(8);
                    list.Add(p);
                }
            }
        }

        public int TreeCount => trees.Count;
    }
}
