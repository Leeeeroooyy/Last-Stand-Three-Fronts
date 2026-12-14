using System;
using System.Collections.Generic;
using LastStand.Core;
using LastStand.Map;
using LastStand.Match;
using LastStand.Units;
using UnityEngine;
using UnityEngine.AI;

namespace LastStand.Creeps
{
    /// <summary>Один лагерь нейтралов: центр, текущие крипы, реакция на нападение.</summary>
    public sealed class NeutralCamp
    {
        private static readonly List<Unit> queryBuffer = new List<Unit>(16);

        public readonly Vector3 Center;
        public readonly NeutralCampType Type;
        public readonly float Facing;
        public readonly List<Unit> Members = new List<Unit>(4);
        private readonly float leashRadius;

        public NeutralCamp(Vector3 center, NeutralCampType type, float facing, float leash)
        {
            Center = center;
            Type = type;
            Facing = facing;
            leashRadius = leash;
        }

        public bool IsCleared
        {
            get
            {
                for (int i = 0; i < Members.Count; i++)
                    if (Members[i] != null && Members[i].IsAlive)
                        return false;
                return true;
            }
        }

        public bool WithinLeash(Vector3 position, float extra = 0f) =>
            CombatMath.FlatDistance(position, Center) <= leashRadius + extra;

        /// <summary>Нападение на любого крипа лагеря — реагирует весь лагерь. Строения не провоцируют лагерь.</summary>
        public void Aggro(Unit attacker)
        {
            if (attacker == null || attacker.IsStructure)
                return;
            for (int i = 0; i < Members.Count; i++)
            {
                Unit m = Members[i];
                if (m == null || !m.IsAlive) continue;
                var ai = m.GetComponent<NeutralCreepAI>();
                if (ai != null) ai.Aggro(attacker);
            }
        }

        /// <summary>Новая цель взамен потерянной: ближайший враг в радиусе привязки лагеря (строения исключены).</summary>
        public Unit FindThreat(Unit self) =>
            UnitRegistry.FindClosest(self.Position, self.Team, TeamFilter.Enemies, self.AcquisitionRange, self,
                includeStructures: false, includeSouls: false) is Unit u && WithinLeash(u.Position) ? u : null;

        /// <summary>Лагерь занят: в центре стоит кто-то не из лагеря (как в Dota — блок респауна).</summary>
        public bool IsBlocked(float radius)
        {
            UnitRegistry.Query(Center, radius, TeamSide.Neutral, TeamFilter.All, queryBuffer);
            for (int i = 0; i < queryBuffer.Count; i++)
                if (!Members.Contains(queryBuffer[i]))
                    return true;
            return false;
        }
    }

    /// <summary>
    /// Создаёт лагеря нейтралов по MatchConfig.neutrals и спавнит крипов: первое появление на firstSpawnTime,
    /// дальше каждые respawnInterval секунд — в пустых и не заблокированных лагерях.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class NeutralCampManager : MonoBehaviour
    {
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        private readonly List<NeutralCamp> camps = new List<NeutralCamp>(16);
        private NeutralSettings settings;
        private MatchConfig config;
        private Transform root;
        private float nextSpawnTime;

        public IReadOnlyList<NeutralCamp> Camps => camps;

        /// <summary>Появился нейтрал: (юнит, номер типа лагеря, номер крипа в лагере) — сервер сообщает клиентам.</summary>
        public static event Action<Unit, int, int> NeutralSpawned;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => NeutralSpawned = null;

        public void Initialize(MatchConfig matchConfig)
        {
            config = matchConfig;
            settings = config != null ? config.neutrals : null;
            if (settings == null || !settings.enabled || settings.camps == null || settings.campTypes == null)
            {
                enabled = false;
                return;
            }

            root = new GameObject("--- Neutral Creeps ---").transform;
            nextSpawnTime = settings.firstSpawnTime;
            foreach (NeutralCampPlacement p in settings.camps)
            {
                if (p.campType < 0 || p.campType >= settings.campTypes.Length)
                    continue;
                if (!TryGroundPoint(p.position, out Vector3 center))
                {
                    Debug.LogWarning($"[Neutrals] Лагерь в точке {p.position} не на NavMesh — пропущен.", this);
                    continue;
                }
                camps.Add(new NeutralCamp(center, settings.campTypes[p.campType], p.facing, settings.leashRadius));
            }
        }

        private void Update()
        {
            MatchManager match = MatchManager.Instance;
            if (settings == null || match == null || match.Phase != MatchPhase.Playing)
                return;
            if (match.MatchTime < nextSpawnTime)
                return;

            nextSpawnTime += Mathf.Max(5f, settings.respawnInterval);
            for (int i = 0; i < camps.Count; i++)
            {
                NeutralCamp camp = camps[i];
                if (camp.IsCleared && !camp.IsBlocked(settings.blockRadius))
                    Spawn(camp);
            }
        }

        private void Spawn(NeutralCamp camp)
        {
            camp.Members.Clear();
            NeutralCreepSpec[] creeps = camp.Type.creeps;
            if (creeps == null || creeps.Length == 0)
                return;

            Quaternion rotation = Quaternion.Euler(0f, camp.Facing, 0f);
            Vector3 lookPoint = camp.Center + rotation * Vector3.forward * 6f;
            int campTypeIndex = Array.IndexOf(settings.campTypes, camp.Type);
            for (int i = 0; i < creeps.Length; i++)
            {
                NeutralCreepSpec spec = creeps[i];

                // Крипы стоят кругом вокруг центра лагеря, первый (самый крупный) — в центре.
                Vector3 offset = i == 0 && creeps.Length > 2
                    ? Vector3.zero
                    : Quaternion.Euler(0f, camp.Facing + 360f * i / creeps.Length, 0f) * Vector3.forward * 1.8f;
                Vector3 pos = camp.Center + offset;
                if (NavMesh.SamplePosition(pos, out NavMeshHit hit, 3f, NavMesh.AllAreas))
                    pos = hit.position;

                Unit unit = CreateNeutral(config, spec, pos, rotation, root);
                if (unit == null)
                    continue;
                GameObject go = unit.gameObject;

                var motor = go.GetComponent<UnitMotor>();
                if (motor != null) motor.EnsureOnNavMesh();

                var ai = go.AddComponent<NeutralCreepAI>();
                ai.Setup(camp, go.transform.position, lookPoint);
                if (spec.abilities != null && spec.abilities.Length > 0)
                    go.AddComponent<NeutralAbilities>().Setup(camp, spec.abilities);
                camp.Members.Add(unit);
                NeutralSpawned?.Invoke(unit, campTypeIndex, i);
            }
        }

        /// <summary>
        /// Модель и характеристики нейтрала без поведения (ИИ, способности, NavMesh — у вызывающего).
        /// Общий код для сервера и для копий у клиентов сетевой игры.
        /// </summary>
        public static Unit CreateNeutral(MatchConfig config, NeutralCreepSpec spec, Vector3 position, Quaternion rotation,
            Transform parent)
        {
            if (config == null || spec == null)
                return null;
            bool ownModel = spec.prefab != null;
            GameObject prefab = ownModel ? spec.prefab : PrefabFor(config, spec.model);
            if (prefab == null)
                return null;

            GameObject go = Instantiate(prefab, position, rotation, parent);
            go.name = $"{spec.name} (Neutral)";

            // Префаб — крип линии: поведение линии заменяем на нейтральное.
            var laneAi = go.GetComponent<CreepAI>();
            if (laneAi != null)
            {
                laneAi.enabled = false;
                Destroy(laneAi);
            }

            var unit = go.GetComponent<Unit>();
            CreepDefinition source = spec.model == CreepType.Ranged ? config.rangedCreep : config.meleeCreep;
            float radius = (source != null ? source.bodyRadius : 0.45f) * spec.scale;
            float barHeight = (source != null ? source.barHeight : 2.1f) * spec.scale;
            unit.Setup(spec.name, UnitKind.Creep, TeamSide.Neutral, spec.stats, radius, barHeight);
            if (!Mathf.Approximately(spec.scale, 1f))
                go.transform.localScale *= spec.scale;
            // Своя модель уже раскрашена; модель линии перекрашиваем, чтобы отличать от крипов линий.
            if (!ownModel && config.neutrals != null)
                Tint(go, spec.tint.a > 0f ? spec.tint : config.neutrals.tint);

            var death = go.GetComponent<UnitDeathHandler>();
            if (death != null && config.unitDeathVfx != null && death.DeathVfx == null)
                death.DeathVfx = config.unitDeathVfx;
            return unit;
        }

        private static GameObject PrefabFor(MatchConfig config, CreepType type)
        {
            CreepDefinition def = type == CreepType.Ranged ? config.rangedCreep : config.meleeCreep;
            if (def == null)
                return null;
            // Модели стороны Dusk (скелеты) — с зелёным оттенком отличаются от крипов линий.
            return def.duskPrefab != null ? def.duskPrefab : def.dawnPrefab;
        }

        private static MaterialPropertyBlock block;

        private static void Tint(GameObject go, Color tint)
        {
            block ??= new MaterialPropertyBlock();
            foreach (Renderer r in go.GetComponentsInChildren<Renderer>(true))
            {
                if (r is ParticleSystemRenderer || r.sharedMaterial == null || !r.sharedMaterial.HasProperty(BaseColorId))
                    continue;
                r.GetPropertyBlock(block);
                block.SetColor(BaseColorId, r.sharedMaterial.GetColor(BaseColorId) * tint);
                r.SetPropertyBlock(block);
            }
        }

        private static bool TryGroundPoint(Vector2 xz, out Vector3 point)
        {
            float y = 2f;
            Terrain terrain = Terrain.activeTerrain;
            if (terrain != null)
                y = terrain.SampleHeight(new Vector3(xz.x, 0f, xz.y)) + terrain.transform.position.y;
            if (NavMesh.SamplePosition(new Vector3(xz.x, y, xz.y), out NavMeshHit hit, 6f, NavMesh.AllAreas))
            {
                point = hit.position;
                return true;
            }
            point = new Vector3(xz.x, y, xz.y);
            return false;
        }

#if UNITY_EDITOR
        private void OnDrawGizmos()
        {
            if (settings == null)
                return;
            Gizmos.color = new Color(0.6f, 0.95f, 0.5f, 0.8f);
            foreach (NeutralCamp camp in camps)
            {
                Gizmos.DrawWireSphere(camp.Center, settings.blockRadius);
                Gizmos.color = new Color(0.6f, 0.95f, 0.5f, 0.25f);
                Gizmos.DrawWireSphere(camp.Center, settings.leashRadius);
                Gizmos.color = new Color(0.6f, 0.95f, 0.5f, 0.8f);
            }
        }
#endif
    }
}
