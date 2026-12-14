using System;
using System.Collections.Generic;
using LastStand.Map;
using UnityEngine;

namespace LastStand.Core
{
    /// <summary>
    /// Реестр активных юнитов и быстрые пространственные запросы без аллокаций.
    /// Юнитов на карте немного (≈ 100), поэтому линейный перебор дешевле физических запросов.
    /// </summary>
    public static class UnitRegistry
    {
        private static readonly List<Unit> units = new List<Unit>(128);
        private static readonly Dictionary<int, Unit> byId = new Dictionary<int, Unit>(256);
        private static int nextId = 1;

        public static IReadOnlyList<Unit> All => units;

        public static event Action<Unit> Registered;
        public static event Action<Unit> Unregistered;

        internal static void Register(Unit unit)
        {
            if (units.Contains(unit))
                return;
            // Постоянный номер юнита на весь матч: по нему приказы ссылаются на цели (в сети — тоже).
            if (unit.Id == 0)
                unit.AssignId(nextId++);
            byId[unit.Id] = unit;
            units.Add(unit);
            Registered?.Invoke(unit);
        }

        internal static void Unregister(Unit unit)
        {
            if (units.Remove(unit))
            {
                if (byId.TryGetValue(unit.Id, out Unit known) && known == unit)
                    byId.Remove(unit.Id);
                Unregistered?.Invoke(unit);
            }
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            units.Clear();
            byId.Clear();
            nextId = 1;
            Registered = null;
            Unregistered = null;
        }

        /// <summary>
        /// Дать юниту заранее известный номер. Нужно в сети: постройки и герои должны иметь одинаковые номера
        /// на сервере и у клиентов, иначе приказ «атаковать юнита N» попадёт не в того.
        /// Выделенные номера берутся из диапазонов <see cref="StructureIdBase"/> и <see cref="HeroIdBase"/>,
        /// которые не пересекаются с обычной нумерацией (крипы, нейтралы).
        /// </summary>
        public static void Reassign(Unit unit, int id)
        {
            if (unit == null || id == 0 || unit.Id == id)
                return;
            if (byId.TryGetValue(id, out Unit other) && other != null && other != unit)
                Debug.LogWarning($"[Units] Номер {id} уже занят юнитом {other.name}, переназначаю на {unit.name}.");
            if (unit.Id != 0 && byId.TryGetValue(unit.Id, out Unit known) && known == unit)
                byId.Remove(unit.Id);
            unit.AssignId(id);
            if (units.Contains(unit))
                byId[id] = unit;
        }

        /// <summary>Номера построек: StructureIdBase + порядковый номер (см. MatchBootstrap).</summary>
        public const int StructureIdBase = 1_000_000;
        /// <summary>Номера героев игроков: HeroIdBase + номер игрока.</summary>
        public const int HeroIdBase = 2_000_000;
        /// <summary>Номера, которые клиент сетевой игры выдаёт сам (до получения серверного номера).</summary>
        public const int ReplicaIdBase = 3_000_000;

        /// <summary>
        /// Клиент сетевой игры: свои временные номера берутся из отдельного диапазона, чтобы не столкнуться
        /// с номерами, которые выдаёт сервер (крипы получают серверные номера через <see cref="Reassign"/>).
        /// </summary>
        public static void UseReplicaIdRange()
        {
            if (nextId < ReplicaIdBase)
                nextId = ReplicaIdBase;
            var low = new List<Unit>();
            foreach (Unit u in units)
                if (u != null && u.Id < StructureIdBase)
                    low.Add(u);
            foreach (Unit u in low)
                Reassign(u, nextId++);
        }

        /// <summary>Юнит по номеру (null — нет такого или он уже не на карте).</summary>
        public static Unit Find(int id) => id != 0 && byId.TryGetValue(id, out Unit u) && u != null ? u : null;

        /// <summary>Ближайший живой юнит по фильтру команды в радиусе (от края до края).</summary>
        /// <param name="includeNeutrals">
        /// false — пропускать юнитов команды <see cref="TeamSide.Neutral"/> (например, башни не трогают нейтралов).
        /// </param>
        /// <param name="includeSouls">false — пропускать души погибших героев (их бьют только герои).</param>
        public static Unit FindClosest(Vector3 position, TeamSide relativeTo, TeamFilter filter, float range,
            Unit exclude = null, bool includeStructures = true, bool includeInvulnerable = false,
            bool includeNeutrals = true, bool includeSouls = true)
        {
            Unit best = null;
            float bestDistance = float.MaxValue;
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u == exclude || !u.IsAlive || !CombatMath.Matches(filter, relativeTo, u.Team))
                    continue;
                if (!includeStructures && u.IsStructure)
                    continue;
                if (!includeInvulnerable && u.IsInvulnerable)
                    continue;
                if (!includeNeutrals && u.Team == TeamSide.Neutral)
                    continue;
                if (!includeSouls && u.IsSoul)
                    continue;

                float d = CombatMath.FlatDistance(position, u.Position) - u.Radius;
                if (d <= range && d < bestDistance)
                {
                    bestDistance = d;
                    best = u;
                }
            }
            return best;
        }

        /// <summary>Заполняет results юнитами в круге (учитывает радиус тела цели).</summary>
        public static void Query(Vector3 center, float radius, TeamSide relativeTo, TeamFilter filter, List<Unit> results,
            bool includeStructures = false)
        {
            results.Clear();
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (!u.IsAlive || !CombatMath.Matches(filter, relativeTo, u.Team))
                    continue;
                if (!includeStructures && u.IsStructure)
                    continue;
                if (CombatMath.FlatDistance(center, u.Position) - u.Radius <= radius)
                    results.Add(u);
            }
        }

        /// <summary>Юниты, задетые отрезком шириной width (для снарядов-линий).</summary>
        public static void QueryCapsule(Vector3 from, Vector3 to, float halfWidth, TeamSide relativeTo, TeamFilter filter,
            List<Unit> results, bool includeStructures = false)
        {
            results.Clear();
            Vector2 a = new Vector2(from.x, from.z);
            Vector2 b = new Vector2(to.x, to.z);
            Vector2 ab = b - a;
            float len2 = Mathf.Max(ab.sqrMagnitude, 1e-6f);
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (!u.IsAlive || !CombatMath.Matches(filter, relativeTo, u.Team))
                    continue;
                if (!includeStructures && u.IsStructure)
                    continue;
                Vector2 p = new Vector2(u.Position.x, u.Position.z);
                float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2);
                if ((a + ab * t - p).magnitude <= halfWidth + u.Radius)
                    results.Add(u);
            }
        }
    }
}
