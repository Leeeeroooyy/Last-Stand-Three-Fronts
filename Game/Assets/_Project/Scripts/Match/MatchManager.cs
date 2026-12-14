using System;
using System.Collections;
using System.Collections.Generic;
using LastStand.Core;
using LastStand.Map;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace LastStand.Match
{
    public enum MatchPhase
    {
        PreGame = 0,
        Playing = 1,
        Ended = 2
    }

    /// <summary>
    /// Состояние матча: таймер, фазы, победа при разрушении Ancient, точки возрождения героев.
    /// </summary>
    [DefaultExecutionOrder(-600)]
    public sealed class MatchManager : MonoBehaviour
    {
        [SerializeField] private MatchConfig config;

        private readonly Dictionary<TeamSide, Transform> heroSpawns = new Dictionary<TeamSide, Transform>();
        private readonly List<MatchPlayer> players = new List<MatchPlayer>(6);

        public static MatchManager Instance { get; private set; }

        public MatchConfig Config => config;
        public MatchPhase Phase { get; private set; } = MatchPhase.PreGame;
        /// <summary>Время матча, с. Во время подготовки отрицательное.</summary>
        public float MatchTime { get; private set; }
        public TeamSide Winner { get; private set; } = TeamSide.Neutral;

        /// <summary>Все участники матча (люди и боты).</summary>
        public IReadOnlyList<MatchPlayer> Players => players;
        /// <summary>Игрок за этим компьютером (null — например, на выделенном сервере).</summary>
        public MatchPlayer LocalPlayer { get; private set; }
        /// <summary>Герой игрока за этим компьютером — его показывают HUD, камера, миникарта.</summary>
        public Unit LocalHero => LocalPlayer != null ? LocalPlayer.Hero : null;
        /// <summary>Команда игрока за этим компьютером — по ней туман войны, цвета полосок, победа/поражение.</summary>
        public TeamSide LocalTeam => LocalPlayer != null ? LocalPlayer.Team : config != null ? config.playerTeam : TeamSide.Dawn;

        /// <summary>Идёт ли фаза Last Stand (время матча достигло respawn.lastStandStartTime).</summary>
        public bool IsLastStand { get; private set; }

        public event Action<MatchPhase> PhaseChanged;
        public event Action<TeamSide> MatchEnded;
        /// <summary>Сменился герой игрока за этим компьютером.</summary>
        public event Action<Unit> LocalHeroChanged;
        /// <summary>Добавлен участник или ему назначен герой.</summary>
        public event Action<MatchPlayer> PlayersChanged;

        /// <summary>
        /// Начало фазы Last Stand (один раз за матч). Точка подключения для смены атмосферы:
        /// UI, звук, свет. Сам MatchManager атмосферу не меняет.
        /// </summary>
        public static event Action LastStandStarted;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => LastStandStarted = null;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Debug.LogWarning("[Match] На сцене два MatchManager — лишний отключён.", this);
                enabled = false;
                return;
            }
            Instance = this;
            Time.timeScale = 1f;
            // Игровая случайность матча (в сети зерно задаст сервер).
            MatchRandom.Reset(Environment.TickCount);
            MatchTime = config != null ? -config.prepTime : 0f;
            if (MatchTime >= 0f)
                Phase = MatchPhase.Playing;
        }

        private void OnEnable() => Unit.AnyDied += OnUnitDied;
        private void OnDisable() => Unit.AnyDied -= OnUnitDied;

        private void OnDestroy()
        {
            if (Instance == this)
                Instance = null;
        }

        private MatchPlayer settingsSentFor;
        private bool sentAutoAttack;

        /// <summary>
        /// Настройки локального игрока, влияющие на его героя. Героя ведёт тот, кто ведёт матч (в сети — сервер),
        /// поэтому они уходят приказом: при появлении игрока и при каждом изменении.
        /// </summary>
        private void SyncLocalSettings()
        {
            MatchPlayer local = LocalPlayer;
            if (local == null)
                return;
            bool autoAttack = GameSettings.AutoAttack;
            local.AutoAttack = autoAttack;
            if (settingsSentFor == local && sentAutoAttack == autoAttack)
                return;
            settingsSentFor = local;
            sentAutoAttack = autoAttack;
            PlayerCommands.SetAutoAttack(autoAttack);
        }

        private void Update()
        {
            if (Phase == MatchPhase.Ended)
                return;

            SyncLocalSettings();

            MatchTime += Time.deltaTime;
            if (Phase == MatchPhase.PreGame && MatchTime >= 0f)
                SetPhase(MatchPhase.Playing);

            if (!IsLastStand && Phase == MatchPhase.Playing && config != null
                && config.respawn != null && MatchTime >= config.respawn.lastStandStartTime)
            {
                IsLastStand = true;
                LastStandStarted?.Invoke();
            }
        }

        /// <summary>
        /// Клиент сетевой игры: время матча с сервера. Небольшие расхождения выравниваются плавно,
        /// большие (подключение посреди матча) — сразу.
        /// </summary>
        public void SyncMatchTime(float serverMatchTime)
        {
            if (Phase == MatchPhase.Ended)
                return;
            float diff = serverMatchTime - MatchTime;
            MatchTime = Mathf.Abs(diff) > 1f ? serverMatchTime : MatchTime + diff * 0.2f;
        }

        /// <summary>Время возрождения героя указанного уровня, если он умирает сейчас, с.</summary>
        public float GetHeroRespawnTime(int heroLevel)
        {
            if (config == null || config.respawn == null)
                return 6f;
            return config.respawn.Evaluate(heroLevel, MatchTime, IsLastStand);
        }

        private void SetPhase(MatchPhase phase)
        {
            Phase = phase;
            PhaseChanged?.Invoke(phase);
        }

        // ---------- Герои ----------

        public void RegisterHeroSpawn(TeamSide side, Transform spawn) => heroSpawns[side] = spawn;

        public Transform GetHeroSpawn(TeamSide side) =>
            heroSpawns.TryGetValue(side, out Transform t) ? t : null;

        // ---------- Участники ----------

        /// <summary>Добавить участника. Первый локальный становится игроком за этим компьютером.</summary>
        public MatchPlayer AddPlayer(MatchPlayer player)
        {
            if (player == null || players.Contains(player))
                return player;
            players.Add(player);
            if (player.IsLocal && LocalPlayer == null)
                LocalPlayer = player;
            PlayersChanged?.Invoke(player);
            return player;
        }

        /// <summary>Убрать участника из матча (бот уступил место человеку). Его героя удаляет вызывающий.</summary>
        public void RemovePlayer(MatchPlayer player)
        {
            if (player == null || !players.Remove(player))
                return;
            if (player == LocalPlayer)
                LocalPlayer = null;
            PlayersChanged?.Invoke(player);
        }

        /// <summary>Назначить участнику героя.</summary>
        public void AssignHero(MatchPlayer player, Unit hero)
        {
            if (player == null)
                return;
            player.Hero = hero;
            PlayersChanged?.Invoke(player);
            if (player == LocalPlayer)
                LocalHeroChanged?.Invoke(hero);
        }

        public MatchPlayer PlayerById(int id)
        {
            for (int i = 0; i < players.Count; i++)
                if (players[i].Id == id) return players[i];
            return null;
        }

        /// <summary>Участник, которому принадлежит герой (null — не герой игрока).</summary>
        public MatchPlayer PlayerOf(Unit hero)
        {
            if (hero == null) return null;
            for (int i = 0; i < players.Count; i++)
                if (players[i].Hero == hero) return players[i];
            return null;
        }

        // ---------- Победа ----------

        private void OnUnitDied(Unit unit, Unit killer)
        {
            if (unit.Kind == UnitKind.Ancient && Phase != MatchPhase.Ended)
                EndMatch(CombatMath.Opponent(unit.Team));
        }

        public void EndMatch(TeamSide winner)
        {
            if (Phase == MatchPhase.Ended)
                return;
            Winner = winner;
            SetPhase(MatchPhase.Ended);
            StartCoroutine(EndSequence(winner));
        }

        private IEnumerator EndSequence(TeamSide winner)
        {
            // Короткое замедление на разрушении Ancient, затем мир замирает под экраном итогов.
            Time.timeScale = 0.25f;
            yield return new WaitForSecondsRealtime(1.6f);
            Time.timeScale = 0f;
            MatchEnded?.Invoke(winner);
        }

        public void Restart()
        {
            // В сетевой игре один участник не может перезапустить матч за всех — выходим в меню.
            if (LastStand.Net.NetworkSession.IsActive)
            {
                LastStand.Net.NetworkSession.Shutdown();
                ExitToMenu();
                return;
            }
            GamePause.Set(false);
            Time.timeScale = 1f;
            Scene scene = SceneManager.GetActiveScene();
#if UNITY_EDITOR
            // В редакторе сцена может отсутствовать в Build Settings — грузим по пути.
            if (scene.buildIndex < 0)
            {
                UnityEditor.SceneManagement.EditorSceneManager.LoadSceneInPlayMode(
                    scene.path, new LoadSceneParameters(LoadSceneMode.Single));
                return;
            }
#endif
            if (!LastStand.UI.LoadingScreen.Load(scene.buildIndex))
                SceneManager.LoadScene(scene.buildIndex);
        }

        /// <summary>Выход в стартовое меню (если сцена меню есть в Build Settings, иначе — перезапуск матча).</summary>
        public void ExitToMenu()
        {
            LastStand.Net.NetworkSession.Shutdown();
            GamePause.Set(false);
            Time.timeScale = 1f;
            if (Application.CanStreamedLevelBeLoaded(SceneNames.MainMenu))
            {
                if (!LastStand.UI.LoadingScreen.Load(SceneNames.MainMenu))
                    SceneManager.LoadScene(SceneNames.MainMenu);
            }
            else
                Restart();
        }

        public static string FormatTime(float seconds)
        {
            bool negative = seconds < 0f;
            int total = Mathf.FloorToInt(Mathf.Abs(seconds));
            if (negative && Mathf.Abs(seconds) - total > 0f) total += 1;
            string s = $"{total / 60:00}:{total % 60:00}";
            return negative ? "-" + s : s;
        }
    }
}
