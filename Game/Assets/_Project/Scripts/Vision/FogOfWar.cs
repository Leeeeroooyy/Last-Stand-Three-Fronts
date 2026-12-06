using System;
using System.Collections.Generic;
using LastStand.CameraControl;
using LastStand.Core;
using LastStand.Map;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace LastStand.Vision
{
    /// <summary>
    /// Туман войны: видимость по командам (сетка на CPU, 10 Гц), текстура тумана для экрана и миникарты,
    /// скрытие вражеских юнитов вне обзора команды игрока.
    /// </summary>
    [DisallowMultipleComponent]
    [DefaultExecutionOrder(-150)]   // после Unit (-200), до PlayerCommander (-100) и UI
    public sealed class FogOfWar : MonoBehaviour
    {
        /// <summary>Половина стороны области тумана по умолчанию, м (= область Map_Overview.png).</summary>
        public const float DefaultWorldHalfSize = 82f;

        private const string OverlayShaderName = "Hidden/LastStand/FogOfWar";
        // Шейдер лежит в папке Resources — так он гарантированно попадает в сборку игры.
        private const string OverlayShaderResourcePath = "FogOfWar";

        private static readonly int FogTexId = Shader.PropertyToID("_LS_FogTex");
        private static readonly int FogBoundsId = Shader.PropertyToID("_LS_FogBounds");
        private static readonly int FogUnexploredId = Shader.PropertyToID("_LS_FogUnexplored");
        private static readonly int FogExploredId = Shader.PropertyToID("_LS_FogExplored");
        private static readonly int FogExploredLevelId = Shader.PropertyToID("_LS_FogExploredLevel");

        // Общий буфер рендереров юнита (без аллокаций при скрытии/показе).
        private static readonly List<Renderer> rendererBuffer = new List<Renderer>(32);

        /// <summary>Область карты по умолчанию в плоскости XZ (x → X, y → Z).</summary>
        public static Rect DefaultWorldBounds { get; } = new Rect(
            -DefaultWorldHalfSize, -DefaultWorldHalfSize, DefaultWorldHalfSize * 2f, DefaultWorldHalfSize * 2f);

        /// <summary>Туман текущей сцены матча. null — тумана нет (меню, тесты).</summary>
        public static FogOfWar Instance { get; private set; }

        private FogOfWarSettings settings;
        private Rect worldBounds = DefaultWorldBounds;
        private TeamSide localTeam = TeamSide.Dawn;
        private bool isActive;
        private bool initialized;

        private VisionGrid dawnGrid;
        private VisionGrid duskGrid;
        private Texture2D fogTexture;
        private byte[] targetLight;
        private byte[] displayLight;
        private byte exploredByte;
        private float tickInterval = 0.1f;
        private float tickTimer;
        private float fadeAccumulator;

        private Material overlayMaterial;
        private FogOfWarRenderPass overlayPass;
        private Camera gameCamera;
        private Action<ScriptableRenderContext, Camera> beginCameraHandler;
        private Action<Unit> registeredHandler;
        private Action<Unit> unregisteredHandler;

        // Последняя видимость не-своих юнитов для LocalTeam (true — видим).
        private readonly Dictionary<Unit, bool> unitVisibility = new Dictionary<Unit, bool>(256);
        // Юниты, у которых сейчас выключена отрисовка (forceRenderingOff).
        private readonly HashSet<Unit> hiddenUnits = new HashSet<Unit>();
        // Новые юниты: оцениваются в LateUpdate того же кадра, чтобы не мелькнуть в тумане.
        private readonly List<Unit> pendingUnits = new List<Unit>(32);
        // События видимости копятся и вызываются после обхода реестра (обработчик может менять реестр).
        private readonly List<Unit> changedUnits = new List<Unit>(32);
        private readonly List<bool> changedStates = new List<bool>(32);

        /// <summary>Видит ли команда игрока юнита. Без тумана (нет Instance или выключен) — true.</summary>
        public static bool CanPlayerSee(Unit unit)
        {
            if (unit == null)
                return false;
            FogOfWar fog = Instance;
            if (fog == null || !fog.isActive)
                return true;
            return fog.IsUnitVisible(unit);
        }

        /// <summary>Область сетки/текстуры в плоскости XZ.</summary>
        public Rect WorldBounds => worldBounds;

        /// <summary>Команда игрока, для которой строится текстура и скрываются юниты.</summary>
        public TeamSide LocalTeam => localTeam;

        /// <summary>false — туман выключен настройкой: всё видно, затемнения нет.</summary>
        public bool IsActive => isActive;

        /// <summary>
        /// R8, яркость: 0 — не разведано, exploredLevel — разведано, 1 — видно сейчас (сглажено по времени).
        /// UV = WorldToUv(pos). Белая 1×1, если туман выключен. Не уничтожать и не менять снаружи.
        /// </summary>
        public Texture FogTexture => isActive && fogTexture != null ? fogTexture : Texture2D.whiteTexture;

        /// <summary>После каждого тика сетки (10 Гц). Без аргументов, без аллокаций.</summary>
        public event Action Updated;

        /// <summary>
        /// Юнит стал видим/невидим для LocalTeam (только не-свои юниты).
        /// Для нового юнита событие приходит, только если он появился невидимым.
        /// </summary>
        public event Action<Unit, bool> UnitVisibilityChanged;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            Instance = null;
            rendererBuffer.Clear();
        }

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Debug.LogWarning($"[Fog] На сцене уже есть FogOfWar ({Instance.name}); лишний компонент на {name} удалён.", this);
                Destroy(this);
                return;
            }
            Instance = this;
        }

        /// <summary>Вызывает MatchBootstrap один раз.</summary>
        public void Initialize(FogOfWarSettings fogSettings, TeamSide team)
        {
            if (initialized)
            {
                Debug.LogWarning($"[Fog] FogOfWar на {name} уже инициализирован; повторный вызов пропущен.", this);
                return;
            }
            initialized = true;

            settings = fogSettings ?? new FogOfWarSettings();
            localTeam = team;
            isActive = settings.enabled;
            if (!isActive)
                return;

            if (localTeam == TeamSide.Neutral)
                Debug.LogWarning($"[Fog] Команда игрока — Neutral: у нейтралов нет обзора, вся карта будет скрыта ({name}).", this);

            int resolution = Mathf.Clamp(settings.resolution, 32, 1024);
            float half = settings.worldHalfSize > 0f ? settings.worldHalfSize : DefaultWorldHalfSize;
            worldBounds = new Rect(-half, -half, half * 2f, half * 2f);
            tickInterval = 1f / Mathf.Max(1f, settings.updateRate);
            exploredByte = (byte)Mathf.Clamp(Mathf.RoundToInt(settings.exploredLevel * 255f), 0, 255);

            dawnGrid = new VisionGrid(resolution, worldBounds);
            duskGrid = new VisionGrid(resolution, worldBounds);
            int maxRadius = MaxVisionRadiusCells(dawnGrid);
            dawnGrid.EnsureSpans(maxRadius);
            duskGrid.EnsureSpans(maxRadius);

            targetLight = new byte[resolution * resolution];
            displayLight = new byte[resolution * resolution];
            fogTexture = new Texture2D(resolution, resolution, TextureFormat.R8, false, true)
            {
                name = "FogOfWar",
                filterMode = FilterMode.Bilinear,
                wrapMode = TextureWrapMode.Clamp,
                hideFlags = HideFlags.DontSave
            };

            Shader.SetGlobalTexture(FogTexId, fogTexture);
            Shader.SetGlobalVector(FogBoundsId, new Vector4(
                worldBounds.xMin, worldBounds.yMin, 1f / worldBounds.width, 1f / worldBounds.height));
            Shader.SetGlobalColor(FogUnexploredId, settings.unexploredColor);
            Shader.SetGlobalColor(FogExploredId, settings.exploredColor);
            Shader.SetGlobalFloat(FogExploredLevelId, Mathf.Clamp(settings.exploredLevel, 0.001f, 0.999f));

            CreateOverlay();
            ResolveGameCamera();

            beginCameraHandler = OnBeginCameraRendering;
            RenderPipelineManager.beginCameraRendering += beginCameraHandler;
            registeredHandler = OnUnitRegistered;
            unregisteredHandler = OnUnitUnregistered;
            UnitRegistry.Registered += registeredHandler;
            UnitRegistry.Unregistered += unregisteredHandler;

            // Первый тик сразу, без плавного проявления — ничего не «выскакивает» в первом кадре.
            Tick();
            Array.Copy(targetLight, displayLight, targetLight.Length);
            UploadTexture();
        }

        // ---------- Запросы ----------

        /// <summary>Клетка точки видна команде сейчас (по последнему тику). Neutral → false. Вне сетки → false.</summary>
        public bool IsVisible(TeamSide team, Vector3 worldPosition)
        {
            if (!isActive)
                return true;
            VisionGrid grid = GetGrid(team);
            return grid != null && grid.TryGetIndex(worldPosition, out int index) && grid.IsVisible(index);
        }

        /// <summary>Клетка точки когда-либо была видна команде. Neutral → false.</summary>
        public bool IsExplored(TeamSide team, Vector3 worldPosition)
        {
            if (!isActive)
                return true;
            VisionGrid grid = GetGrid(team);
            return grid != null && grid.TryGetIndex(worldPosition, out int index) && grid.IsExplored(index);
        }

        /// <summary>Видит ли команда юнита: свои — всегда; иначе по клетке позиции юнита.</summary>
        public bool IsUnitVisibleTo(TeamSide team, Unit unit)
        {
            if (unit == null)
                return false;
            if (!isActive || unit.Team == team)
                return true;
            return IsVisible(team, unit.Position);
        }

        /// <summary>То же для LocalTeam.</summary>
        public bool IsUnitVisible(Unit unit) => IsUnitVisibleTo(localTeam, unit);

        /// <summary>UV текстуры тумана для мировой точки (без ограничения 0..1).</summary>
        public Vector2 WorldToUv(Vector3 worldPosition) => new Vector2(
            (worldPosition.x - worldBounds.xMin) / worldBounds.width,
            (worldPosition.z - worldBounds.yMin) / worldBounds.height);

        /// <summary>Мировая точка для UV текстуры тумана (y = 0).</summary>
        public Vector3 UvToWorld(Vector2 uv) => new Vector3(
            worldBounds.xMin + uv.x * worldBounds.width,
            0f,
            worldBounds.yMin + uv.y * worldBounds.height);

        // ---------- Цикл ----------

        private void Update()
        {
            if (!isActive)
                return;

            float dt = Time.deltaTime;
            tickTimer += dt;
            if (tickTimer >= tickInterval)
            {
                tickTimer -= tickInterval;
                if (tickTimer >= tickInterval)
                    tickTimer = 0f; // после долгого кадра не догоняем пропущенные тики
                Tick();
            }

            FadeDisplay(dt);
        }

        private void LateUpdate()
        {
            if (!isActive || pendingUnits.Count == 0)
                return;

            for (int i = 0; i < pendingUnits.Count; i++)
            {
                Unit u = pendingUnits[i];
                if (u != null && u.isActiveAndEnabled)
                    EvaluateUnit(u);
            }
            pendingUnits.Clear();
            RaiseVisibilityEvents();
        }

        private void OnDisable()
        {
            // Выключенный туман не должен оставлять невидимых юнитов.
            ShowAllHidden();
            unitVisibility.Clear();
        }

        private void OnDestroy()
        {
            if (beginCameraHandler != null)
                RenderPipelineManager.beginCameraRendering -= beginCameraHandler;
            if (registeredHandler != null)
                UnitRegistry.Registered -= registeredHandler;
            if (unregisteredHandler != null)
                UnitRegistry.Unregistered -= unregisteredHandler;
            beginCameraHandler = null;
            registeredHandler = null;
            unregisteredHandler = null;

            ShowAllHidden();
            unitVisibility.Clear();
            pendingUnits.Clear();

            if (fogTexture != null)
            {
                Shader.SetGlobalTexture(FogTexId, Texture2D.whiteTexture);
                Destroy(fogTexture);
                fogTexture = null;
            }
            if (overlayMaterial != null)
            {
                Destroy(overlayMaterial);
                overlayMaterial = null;
            }
            overlayPass = null;
            isActive = false;

            if (Instance == this)
                Instance = null;
        }

        private void Tick()
        {
            dawnGrid.Clear();
            duskGrid.Clear();

            IReadOnlyList<Unit> units = UnitRegistry.All;
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u == null || !u.IsAlive)
                    continue;
                VisionGrid grid = GetGrid(u.Team);
                UnitStats stats = u.BaseStats;
                if (grid == null || stats == null || stats.visionRange <= 0f)
                    continue;
                grid.StampDisc(u.Position, WeatherEffects.VisionRange(u, stats.visionRange));
            }
            dawnGrid.MergeExplored();
            duskGrid.MergeExplored();

            BuildTargetLight();

            // Эффекты, прикреплённые к скрытому юниту после скрытия, тоже прячем.
            foreach (Unit u in hiddenUnits)
                if (u != null)
                    SetRenderingOff(u, true);

            for (int i = 0; i < units.Count; i++)
                EvaluateUnit(units[i]);

            RaiseVisibilityEvents();
            Updated?.Invoke();
        }

        private void BuildTargetLight()
        {
            VisionGrid local = GetGrid(localTeam);
            if (local == null)
            {
                Array.Clear(targetLight, 0, targetLight.Length);
                return;
            }
            byte[] visible = local.VisibleCells;
            byte[] explored = local.ExploredCells;
            for (int k = 0; k < targetLight.Length; k++)
                targetLight[k] = visible[k] != 0 ? (byte)255 : explored[k] != 0 ? exploredByte : (byte)0;
        }

        private void FadeDisplay(float dt)
        {
            fadeAccumulator += settings.fadeSpeed * 255f * dt;
            int step = (int)fadeAccumulator;
            if (step <= 0)
                return;
            fadeAccumulator -= step;
            if (step > 255) step = 255;

            bool changed = false;
            for (int k = 0; k < displayLight.Length; k++)
            {
                int d = displayLight[k];
                int t = targetLight[k];
                if (d == t)
                    continue;
                d = d < t ? Math.Min(d + step, t) : Math.Max(d - step, t);
                displayLight[k] = (byte)d;
                changed = true;
            }

            if (changed)
                UploadTexture();
            else
                fadeAccumulator = 0f;
        }

        private void UploadTexture()
        {
            if (fogTexture == null)
                return;
            fogTexture.SetPixelData(displayLight, 0);
            fogTexture.Apply(false);
        }

        // ---------- Юниты ----------

        private void EvaluateUnit(Unit u)
        {
            if (u == null)
                return;

            if (u.Team == localTeam)
            {
                // Свой юнит (в том числе сменивший команду) всегда видим.
                unitVisibility.Remove(u);
                if (hiddenUnits.Remove(u))
                    SetRenderingOff(u, false);
                return;
            }

            bool visible = IsVisible(localTeam, u.Position);

            // Постройки не прячем: они остаются «запомненными» и затемняются только экраном тумана.
            if (!visible && !u.IsStructure)
            {
                if (hiddenUnits.Add(u))
                    SetRenderingOff(u, true);
            }
            else if (hiddenUnits.Remove(u))
            {
                SetRenderingOff(u, false);
            }

            if (unitVisibility.TryGetValue(u, out bool was))
            {
                if (was == visible)
                    return;
            }
            else if (visible)
            {
                unitVisibility[u] = true;
                return;
            }

            unitVisibility[u] = visible;
            changedUnits.Add(u);
            changedStates.Add(visible);
        }

        private void RaiseVisibilityEvents()
        {
            if (changedUnits.Count == 0)
                return;
            Action<Unit, bool> handler = UnitVisibilityChanged;
            if (handler != null)
                for (int i = 0; i < changedUnits.Count; i++)
                    if (changedUnits[i] != null)
                        handler(changedUnits[i], changedStates[i]);
            changedUnits.Clear();
            changedStates.Clear();
        }

        private void OnUnitRegistered(Unit u)
        {
            if (u != null)
                pendingUnits.Add(u);
        }

        private void OnUnitUnregistered(Unit u)
        {
            pendingUnits.Remove(u);
            unitVisibility.Remove(u);
            hiddenUnits.Remove(u);
            // Смерть, возврат в пул, выключение: отрисовку всегда возвращаем.
            if (u != null)
                SetRenderingOff(u, false);
        }

        private void ShowAllHidden()
        {
            foreach (Unit u in hiddenUnits)
                if (u != null)
                    SetRenderingOff(u, false);
            hiddenUnits.Clear();
        }

        /// <summary>Скрывает/показывает все рендереры юнита через forceRenderingOff (Renderer.enabled не трогаем).</summary>
        private static void SetRenderingOff(Unit u, bool off)
        {
            u.GetComponentsInChildren(true, rendererBuffer);
            for (int i = 0; i < rendererBuffer.Count; i++)
            {
                Renderer r = rendererBuffer[i];
                if (r != null)
                    r.forceRenderingOff = off;
            }
            rendererBuffer.Clear();
        }

        // ---------- Отрисовка ----------

        private void CreateOverlay()
        {
            Shader shader = settings.overlayShader;
            if (shader == null)
                shader = Shader.Find(OverlayShaderName);
            if (shader == null)
                shader = Resources.Load<Shader>(OverlayShaderResourcePath);

            if (shader == null || !shader.isSupported)
            {
                Debug.LogWarning($"[Fog] Шейдер {OverlayShaderName} не найден или не поддерживается — затемнение экрана выключено, " +
                                 $"логика тумана работает ({name}).", this);
                return;
            }

            overlayMaterial = new Material(shader)
            {
                name = "FogOfWar Overlay",
                hideFlags = HideFlags.HideAndDontSave
            };
            overlayPass = new FogOfWarRenderPass(overlayMaterial);
        }

        private void ResolveGameCamera()
        {
            var controller = FindAnyObjectByType<MobaCameraController>();
            if (controller != null)
                gameCamera = controller.GetComponent<Camera>();
            if (gameCamera == null)
                gameCamera = Camera.main;
            if (gameCamera == null)
                Debug.LogWarning($"[Fog] Не найдена игровая камера — затемнение экрана будет только у камеры с тегом MainCamera ({name}).", this);
        }

        private void OnBeginCameraRendering(ScriptableRenderContext context, Camera cam)
        {
            if (!isActive || overlayPass == null || overlayMaterial == null || !isActiveAndEnabled)
                return;
            if (cam == null || cam.cameraType != CameraType.Game)
                return;
            if (gameCamera != null ? cam != gameCamera : !cam.CompareTag("MainCamera"))
                return;

            UniversalAdditionalCameraData data = cam.GetUniversalAdditionalCameraData();
            if (data == null)
                return;
            ScriptableRenderer cameraRenderer = data.scriptableRenderer;
            if (cameraRenderer != null)
                cameraRenderer.EnqueuePass(overlayPass);
        }

        // ---------- Служебное ----------

        private VisionGrid GetGrid(TeamSide team) => team switch
        {
            TeamSide.Dawn => dawnGrid,
            TeamSide.Dusk => duskGrid,
            _ => null
        };

        private static int MaxVisionRadiusCells(VisionGrid grid)
        {
            float max = 16f; // обзор башни по умолчанию; больший радиус достроится при первом появлении
            IReadOnlyList<Unit> units = UnitRegistry.All;
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u != null && u.BaseStats != null && u.BaseStats.visionRange > max)
                    max = u.BaseStats.visionRange;
            }
            return grid.RadiusInCells(max);
        }
    }
}
