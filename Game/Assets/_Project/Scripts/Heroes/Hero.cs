using System;
using System.Collections;
using LastStand.Abilities;
using LastStand.Core;
using LastStand.Economy;
using LastStand.Match;
using LastStand.Units;
using UnityEngine;

namespace LastStand.Heroes
{
    /// <summary>
    /// Герой: связывает определение (HeroDefinition) с компонентами и отвечает за смерть/возрождение.
    /// </summary>
    [RequireComponent(typeof(Unit), typeof(HeroController), typeof(HeroAbilities))]
    [DisallowMultipleComponent]
    public sealed class Hero : MonoBehaviour
    {
        [SerializeField] private HeroDefinition definition;

        private Unit unit;
        private UnitMotor motor;
        private Renderer[] renderers;
        private Coroutine respawnRoutine;
        private HeroProgression progression;
        private HeroInventory inventory;

        public HeroDefinition Definition => definition;
        public Unit Unit => unit;
        public int Level => progression != null ? progression.Level : 1;
        public HeroProgression Progression => progression;
        public HeroInventory Inventory => inventory;
        public bool IsRespawning => respawnRoutine != null;
        public float RespawnRemaining { get; private set; }
        /// <summary>Полное время текущего возрождения, с (от него считается награда святилища Пути души).</summary>
        public float RespawnTotal { get; private set; }

        public event Action<Hero> Respawned;

        private void Awake()
        {
            unit = GetComponent<Unit>();
            motor = GetComponent<UnitMotor>();
            renderers = GetComponentsInChildren<Renderer>(true);
        }

        private void OnEnable() => unit.Died += OnDied;
        private void OnDisable() => unit.Died -= OnDied;

        /// <summary>Применяет определение героя: характеристики, способности, команда.</summary>
        public void Initialize(HeroDefinition def, Map.TeamSide team)
        {
            definition = def;
            unit.Setup(def.heroName, UnitKind.Hero, team, def.stats, def.bodyRadius, def.barHeight);
            GetComponent<HeroAbilities>().Setup(def.abilities);

            // Экономика героя: золото, опыт, уровни, инвентарь (числа — MatchConfig.economy).
            MatchManager match = MatchManager.Instance;
            EconomySettings economy = match != null && match.Config != null ? match.Config.economy : null;
            progression = GetComponent<HeroProgression>();
            if (progression == null) progression = gameObject.AddComponent<HeroProgression>();
            progression.Initialize(def, economy);
            inventory = GetComponent<HeroInventory>();
            if (inventory == null) inventory = gameObject.AddComponent<HeroInventory>();
            inventory.Initialize(economy);
            var teleport = GetComponent<HeroTeleport>();
            if (teleport == null) teleport = gameObject.AddComponent<HeroTeleport>();
            teleport.Initialize(economy);
        }

        private void OnDied(Unit u, Unit killer)
        {
            if (respawnRoutine != null)
                StopCoroutine(respawnRoutine);
            respawnRoutine = StartCoroutine(RespawnRoutine());
        }

        private IEnumerator RespawnRoutine()
        {
            MatchManager match = MatchManager.Instance;
            // Время растёт с уровнем героя и временем матча, в фазе Last Stand умножается (MatchConfig.respawn).
            float time = match != null ? match.GetHeroRespawnTime(Level) : 6f;
            RespawnRemaining = time;
            RespawnTotal = time;

            bool hidden = false;
            while (RespawnRemaining > 0f)
            {
                RespawnRemaining -= Time.deltaTime;
                if (!hidden && time - RespawnRemaining > 2.4f)
                {
                    SetVisible(false);
                    hidden = true;
                }
                yield return null;
            }

            RespawnRemaining = 0f;
            if (unit.IsReplica)
            {
                // Копия в сетевой игре: возрождает сервер, здесь только ждём его сообщения.
                while (!unit.IsAlive)
                    yield return null;
                SetVisible(true);
                respawnRoutine = null;
                Respawned?.Invoke(this);
                yield break;
            }
            Transform spawn = match != null ? match.GetHeroSpawn(unit.Team) : null;
            Vector3 pos = spawn != null ? spawn.position : transform.position;
            Quaternion rot = spawn != null ? spawn.rotation : transform.rotation;
            motor.Teleport(pos, rot);
            unit.Revive();
            SetVisible(true);
            respawnRoutine = null;
            Respawned?.Invoke(this);
        }

        /// <summary>
        /// Сократить идущее возрождение: оставшееся время становится remaining (только уменьшается).
        /// Вызывает Путь души (сервер) и сеть (копия героя у клиента — чтобы таймер совпал с сервером).
        /// </summary>
        public void ShortenRespawn(float remaining)
        {
            if (!IsRespawning)
                return;
            RespawnRemaining = Mathf.Clamp(remaining, 0f, RespawnRemaining);
        }

        private void SetVisible(bool visible)
        {
            for (int i = 0; i < renderers.Length; i++)
                if (renderers[i] != null)
                    renderers[i].enabled = visible;
        }
    }
}
