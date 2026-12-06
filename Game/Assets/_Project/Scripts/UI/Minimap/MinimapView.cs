using System;
using System.Collections.Generic;
using LastStand.CameraControl;
using LastStand.Core;
using LastStand.Heroes;
using LastStand.Map;
using LastStand.Match;
using LastStand.Vision;
using Unity.Collections;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.EventSystems;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;
using UnityEngine.UI;

namespace LastStand.UI.Minimap
{
    /// <summary>
    /// Миникарта в стиле Dota 2: левый нижний угол HUD, север (+Z) вверху.
    /// Слои: фон (снимок карты сверху, делается один раз при создании) → туман войны →
    /// лагеря → постройки → крипы → герои → контур обзора камеры → пинги.
    /// Строится кодом поверх HUD (как EconomyHudView), пересборка HUD.prefab не нужна.
    /// Управление: ЛКМ / перетаскивание — камера; ПКМ — герой идёт в точку; Alt + ЛКМ — пинг.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MinimapView : MonoBehaviour, IPointerDownHandler, IDragHandler, IPointerUpHandler
    {
        /// <summary>Размер миникарты при 1920×1080, пикс. холста; размеры значков заданы для него.</summary>
        public const float ReferenceSize = 272f;

        private const float DefaultExploredLevel = 0.5f;
        private const float CameraSearchInterval = 1f;
        private const float BackgroundCameraHeight = 200f;
        private static readonly int ExploredLevelId = Shader.PropertyToID("_LS_FogExploredLevel");
        private static readonly Color PanelColor = new Color(0.055f, 0.07f, 0.11f, 0.92f);
        private static readonly Color EmptyMapColor = new Color(0.12f, 0.15f, 0.2f, 1f);

        [Header("Размещение")]
        [Tooltip("Наибольший размер, пикс. холста.")]
        [SerializeField] private float maxSize = ReferenceSize;
        [Tooltip("Наименьший размер на узких экранах, пикс. холста (ниже — перекрывает портрет).")]
        [SerializeField] private float minSize = 200f;
        [Tooltip("Отступ от краёв экрана и от панели героя, пикс. холста.")]
        [SerializeField] private float margin = 12f;
        [Tooltip("Ширина рамки вокруг карты, пикс. холста.")]
        [SerializeField] private float frameInset = 3f;

        [Header("Фон")]
        [Tooltip("Разрешение снимка карты сверху, пикс.")]
        [SerializeField] private int backgroundResolution = 512;

        [Header("Туман")]
        [Tooltip("Доля силы тумана в разведанной, но невидимой сейчас области (0..1).")]
        [Range(0f, 1f)] [SerializeField] private float exploredFogStrength = 0.5f;

        [Header("Обновление")]
        [Tooltip("Обновлений значков в секунду.")]
        [SerializeField] private float iconRate = 30f;
        [Tooltip("Обновлений слоя тумана в секунду.")]
        [SerializeField] private float fogRate = 15f;

        [Header("Ввод")]
        [Tooltip("Наименьший промежуток между пингами, с.")]
        [SerializeField] private float pingCooldown = 0.5f;
        [Tooltip("Радиус поиска точки NavMesh для приказа движения, м.")]
        [SerializeField] private float moveSampleRadius = 30f;
        [Tooltip("Толщина контура обзора камеры, пикс. холста.")]
        [SerializeField] private float outlineThickness = 1.5f;

        /// <summary>Игрок поставил пинг (точка мира). Для звука и будущих союзников.</summary>
        public static event Action<Vector3> Pinged;

        private Canvas canvas;
        private RectTransform canvasRect;
        private RectTransform root;
        private RectTransform mapRect;
        private RectTransform heroContent;
        private RawImage mapImage;
        private RawImage fogImage;
        private MinimapIconLayer icons;
        private MinimapViewOutline outline;
        private MinimapPingView pings;
        private MinimapSprites sprites;

        private UiTheme theme;
        private UiTheme fallbackTheme;
        private Color neutralColor, pingColor, moveColor, fogColor;

        private Texture2D background;
        private Texture2D fogTexture;
        private readonly byte[] fogAlpha = new byte[256];
        private float fogLutLevel = -1f;
        private byte[] lastFogSource;
        private bool fogWarned;

        private MobaCameraController cameraController;
        private Camera gameCamera;
        private float nextCameraSearch;
        private readonly Vector3[] viewCorners = new Vector3[4];
        private readonly Vector3[] rectCorners = new Vector3[4];

        private Rect worldBounds;
        private Vector2 mapSize = new Vector2(ReferenceSize, ReferenceSize);
        private Vector2 lastCanvasSize;
        private float scale = 1f;
        private float nextIconTick;
        private float nextFogTick;

        private bool dragging;
        private float nextPingTime;
        private Unit orderHero;
        private HeroController orderController;

        // =====================================================================

        /// <summary>Создать миникарту поверх HUD (вызывает бутстрап матча). Повторный вызов возвращает существующую.</summary>
        public static MinimapView Attach()
        {
            var hud = FindAnyObjectByType<HeroHudView>();
            Canvas canvas = hud != null ? hud.GetComponentInParent<Canvas>() : FindAnyObjectByType<Canvas>();
            if (canvas == null)
            {
                Debug.LogWarning("[Minimap] Нет Canvas HUD — миникарта не создана.");
                return null;
            }
            canvas = canvas.rootCanvas;
            var existing = canvas.GetComponentInChildren<MinimapView>(true);
            if (existing != null)
                return existing;

            var go = new GameObject("Minimap", typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(canvas.transform, false);
            PlaceInHierarchy(rt, canvas, hud);
            var view = go.AddComponent<MinimapView>();
            view.Build(canvas, hud);
            return view;
        }

        /// <summary>После панели героя, перед подсказкой (подсказка, итоги и пауза остаются выше).</summary>
        private static void PlaceInHierarchy(RectTransform rt, Canvas canvas, HeroHudView hud)
        {
            var tooltip = canvas.GetComponentInChildren<TooltipView>(true);
            if (tooltip != null && tooltip.transform.parent == canvas.transform)
                rt.SetSiblingIndex(tooltip.transform.GetSiblingIndex());
            else if (hud != null && hud.transform.parent == canvas.transform)
                rt.SetSiblingIndex(hud.transform.GetSiblingIndex() + 1);
        }

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Pinged = null;

        private void Build(Canvas targetCanvas, HeroHudView hud)
        {
            canvas = targetCanvas;
            canvasRect = (RectTransform)canvas.transform;
            heroContent = hud != null ? hud.transform.Find("Content") as RectTransform : null;

            theme = hud != null ? hud.Theme : null;
            if (theme == null)
            {
                fallbackTheme = ScriptableObject.CreateInstance<UiTheme>();
                theme = fallbackTheme;
            }
            neutralColor = theme.minimapNeutral;
            pingColor = theme.minimapPing;
            moveColor = theme.minimapMove;
            fogColor = theme.minimapFog;

            sprites = new MinimapSprites();
            FogOfWar fog = FogOfWar.Instance;
            worldBounds = fog != null ? fog.WorldBounds : FogOfWar.DefaultWorldBounds;

            // Корень: панель-рамка в левом нижнем углу.
            root = (RectTransform)transform;
            root.anchorMin = root.anchorMax = Vector2.zero;
            root.pivot = Vector2.zero;
            root.anchoredPosition = new Vector2(margin, margin);
            root.sizeDelta = new Vector2(maxSize, maxSize);
            var frame = gameObject.AddComponent<Image>();
            frame.color = PanelColor;
            frame.raycastTarget = true; // клик по рамке не уходит в мир
            var border = gameObject.AddComponent<Outline>();
            Color borderColor = theme.goldDim;
            borderColor.a = 0.9f;
            border.effectColor = borderColor;
            border.effectDistance = new Vector2(1.5f, -1.5f);

            // Карта — единственная цель лучей внутри рамки.
            mapRect = Child("Map", root);
            mapRect.offsetMin = new Vector2(frameInset, frameInset);
            mapRect.offsetMax = new Vector2(-frameInset, -frameInset);
            mapImage = mapRect.gameObject.AddComponent<RawImage>();
            mapImage.raycastTarget = true;
            background = RenderBackground(worldBounds);
            if (background != null)
            {
                mapImage.texture = background;
                mapImage.color = Color.white;
            }
            else
            {
                mapImage.color = EmptyMapColor;
            }
            mapImage.uvRect = new Rect(0f, 0f, 1f, 1f);

            RectTransform fogRect = Child("Fog", mapRect);
            fogImage = fogRect.gameObject.AddComponent<RawImage>();
            fogImage.raycastTarget = false;
            fogImage.enabled = false;

            // Значки, контур и пинги — во вложенном Canvas: частые изменения не перестраивают весь HUD.
            RectTransform iconRoot = Child("Icons", mapRect);
            iconRoot.gameObject.AddComponent<Canvas>();
            iconRoot.gameObject.AddComponent<RectMask2D>();
            icons = iconRoot.gameObject.AddComponent<MinimapIconLayer>();
            icons.Initialize(this, sprites);

            RectTransform outlineRect = Child("ViewOutline", iconRoot);
            outline = outlineRect.gameObject.AddComponent<MinimapViewOutline>();
            outline.raycastTarget = false;
            outline.Thickness = outlineThickness;
            Color outlineColor = theme.cream;
            outlineColor.a = 0.9f;
            outline.color = outlineColor;

            RectTransform pingMapLayer = Child("Pings", iconRoot);
            var screenLayer = new GameObject("Minimap Screen Pings", typeof(RectTransform));
            var screenRect = (RectTransform)screenLayer.transform;
            screenRect.SetParent(canvasRect, false);
            screenRect.SetSiblingIndex(root.GetSiblingIndex() + 1);
            screenRect.anchorMin = Vector2.zero;
            screenRect.anchorMax = Vector2.one;
            screenRect.offsetMin = screenRect.offsetMax = Vector2.zero;
            pings = screenLayer.AddComponent<MinimapPingView>();
            pings.Initialize(this, canvas, pingMapLayer, sprites);

            FindCamera();
            UpdateLayout(true);
        }

        private void OnDestroy()
        {
            if (pings != null) Destroy(pings.gameObject);
            if (sprites != null) sprites.Dispose();
            if (background != null) Destroy(background);
            if (fogTexture != null) Destroy(fogTexture);
            if (fallbackTheme != null) Destroy(fallbackTheme);
        }

        // ---------------- Координаты ----------------

        /// <summary>Цвет стороны для значков.</summary>
        internal Color TeamColor(TeamSide side)
        {
            switch (side)
            {
                case TeamSide.Dawn: return theme.dawn;
                case TeamSide.Dusk: return theme.dusk;
                default: return neutralColor;
            }
        }

        /// <summary>Цвет нейтральных крипов и лагерей.</summary>
        internal Color NeutralColor => neutralColor;

        /// <summary>Точка мира → локальная точка в прямоугольнике карты (начало в центре).</summary>
        internal Vector2 WorldToMap(Vector3 world)
        {
            float u = (world.x - worldBounds.xMin) / worldBounds.width;
            float v = (world.z - worldBounds.yMin) / worldBounds.height;
            return new Vector2((u - 0.5f) * mapSize.x, (v - 0.5f) * mapSize.y);
        }

        /// <summary>Локальная точка карты → точка мира на высоте земли камеры (за краем — прижимается к краю).</summary>
        private Vector3 MapToWorld(Vector2 local)
        {
            float u = Mathf.Clamp01(local.x / mapSize.x + 0.5f);
            float v = Mathf.Clamp01(local.y / mapSize.y + 0.5f);
            float y = cameraController != null ? cameraController.GroundHeight : 0f;
            return new Vector3(worldBounds.xMin + u * worldBounds.width, y, worldBounds.yMin + v * worldBounds.height);
        }

        // ---------------- Обновление ----------------

        private void LateUpdate()
        {
            float now = Time.unscaledTime;
            FogOfWar fog = FogOfWar.Instance;
            if (fog != null) worldBounds = fog.WorldBounds;

            UpdateLayout(false);

            if (now >= nextFogTick)
            {
                nextFogTick = now + 1f / Mathf.Max(1f, fogRate);
                UpdateFogLayer(fog);
            }

            if (now >= nextIconTick)
            {
                nextIconTick = now + 1f / Mathf.Max(1f, iconRate);
                icons.Tick(scale, LocalTeam(fog), fog);
            }

            if (cameraController == null && now >= nextCameraSearch)
                FindCamera();
            UpdateOutline();

            pings.Tick(Time.unscaledDeltaTime, scale, gameCamera);
        }

        private static TeamSide LocalTeam(FogOfWar fog)
        {
            if (fog != null) return fog.LocalTeam;
            MatchManager match = MatchManager.Instance;
            return match != null ? match.LocalTeam : TeamSide.Dawn;
        }

        /// <summary>
        /// Размер = свободное место слева от контента панели героя минус отступы, в пределах [minSize, maxSize].
        /// Пересчитывается при смене размера холста (разрешение, масштаб интерфейса).
        /// </summary>
        private void UpdateLayout(bool force)
        {
            Vector2 canvasSize = canvasRect.rect.size;
            if (!force && canvasSize == lastCanvasSize)
                return;
            lastCanvasSize = canvasSize;

            float size = maxSize;
            if (heroContent != null)
            {
                heroContent.GetWorldCorners(rectCorners);
                float left = canvasRect.InverseTransformPoint(rectCorners[0]).x - canvasRect.rect.xMin;
                size = Mathf.Clamp(left - 2f * margin, minSize, maxSize);
            }
            root.sizeDelta = new Vector2(size, size);
            float inner = Mathf.Max(1f, size - 2f * frameInset);
            mapSize = new Vector2(inner, inner);
            scale = size / ReferenceSize;
            if (outline != null) outline.Thickness = outlineThickness * Mathf.Max(0.75f, scale);
        }

        private void FindCamera()
        {
            nextCameraSearch = Time.unscaledTime + CameraSearchInterval;
            cameraController = FindAnyObjectByType<MobaCameraController>();
            gameCamera = cameraController != null ? cameraController.GetComponent<Camera>() : null;
            if (gameCamera == null) gameCamera = Camera.main;
        }

        private void UpdateOutline()
        {
            if (cameraController != null && cameraController.TryGetGroundViewCorners(viewCorners))
                outline.SetPoints(WorldToMap(viewCorners[0]), WorldToMap(viewCorners[1]),
                    WorldToMap(viewCorners[2]), WorldToMap(viewCorners[3]));
            else
                outline.ClearPoints();
        }

        // ---------------- Туман ----------------

        /// <summary>
        /// Копирует яркость тумана (R8) в собственную RGBA-текстуру: цвет — minimapFog, прозрачность по таблице.
        /// Так слой рисуется стандартным UI-материалом и не зависит от включения шейдера в сборку.
        /// </summary>
        private void UpdateFogLayer(FogOfWar fog)
        {
            Texture2D source = fog != null && fog.IsActive ? fog.FogTexture as Texture2D : null;
            if (source == null || !source.isReadable || source.format != TextureFormat.R8)
            {
                if (source != null && !fogWarned)
                {
                    fogWarned = true;
                    Debug.LogWarning($"[Minimap] Текстура тумана '{source.name}' не R8 или нечитаема — слой тумана на миникарте выключен.", this);
                }
                if (fogImage.enabled) fogImage.enabled = false;
                return;
            }

            int w = source.width, h = source.height;
            if (fogTexture == null || fogTexture.width != w || fogTexture.height != h)
            {
                if (fogTexture != null) Destroy(fogTexture);
                fogTexture = new Texture2D(w, h, TextureFormat.RGBA32, false, false)
                {
                    name = "MinimapFog",
                    filterMode = FilterMode.Bilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
                lastFogSource = new byte[w * h];
                fogLutLevel = -1f; // перезаполнить всё
                fogImage.texture = fogTexture;
            }

            float level = Shader.GetGlobalFloat(ExploredLevelId);
            if (level <= 0f || level >= 1f) level = DefaultExploredLevel; // туман не задал уровень
            bool full = false;
            if (!Mathf.Approximately(level, fogLutLevel))
            {
                fogLutLevel = level;
                BuildFogLut(level);
                full = true;
            }

            NativeArray<byte> src = source.GetPixelData<byte>(0);
            NativeArray<Color32> dst = fogTexture.GetPixelData<Color32>(0);
            int count = Mathf.Min(src.Length, Mathf.Min(dst.Length, lastFogSource.Length));
            Color32 rgb = fogColor;
            bool changed = false;
            for (int i = 0; i < count; i++)
            {
                byte l = src[i];
                if (!full && l == lastFogSource[i]) continue;
                lastFogSource[i] = l;
                dst[i] = new Color32(rgb.r, rgb.g, rgb.b, fogAlpha[l]);
                changed = true;
            }
            if (changed) fogTexture.Apply(false);
            if (!fogImage.enabled) fogImage.enabled = true;
        }

        /// <summary>Яркость → прозрачность: не разведано — полная сила, разведано — exploredFogStrength, видно — 0.</summary>
        private void BuildFogLut(float level)
        {
            float strength = fogColor.a;
            for (int i = 0; i < 256; i++)
            {
                float light = i / 255f;
                float explored = Mathf.Clamp01(light / level);
                float visible = Mathf.Clamp01((light - level) / (1f - level));
                float a = strength * Mathf.Lerp(1f, exploredFogStrength, explored) * (1f - visible);
                fogAlpha[i] = (byte)Mathf.RoundToInt(Mathf.Clamp01(a) * 255f);
            }
        }

        // ---------------- Ввод ----------------

        public void OnPointerDown(PointerEventData e)
        {
            dragging = false;
            if (!InputAllowed() || !TryEventToWorld(e, out Vector3 world))
                return;

            if (e.button == PointerEventData.InputButton.Left)
            {
                // Выбор точки для свитка телепортации — по миникарте, как в Dota.
                var commander = LastStand.Controls.PlayerCommander.Instance;
                if (commander != null && commander.IsTargetingTeleport)
                {
                    commander.ConfirmTeleport(world);
                    return;
                }
                Keyboard kb = Keyboard.current;
                if (kb != null && kb.altKey.isPressed)
                {
                    TryPing(world);
                }
                else
                {
                    dragging = true;
                    MoveCamera(world);
                }
            }
            else if (e.button == PointerEventData.InputButton.Right)
            {
                OrderMove(world);
            }
        }

        public void OnDrag(PointerEventData e)
        {
            if (!dragging || e.button != PointerEventData.InputButton.Left)
                return;
            if (!InputAllowed())
            {
                dragging = false;
                return;
            }
            if (TryEventToWorld(e, out Vector3 world))
                MoveCamera(world);
        }

        public void OnPointerUp(PointerEventData e)
        {
            if (e.button == PointerEventData.InputButton.Left)
                dragging = false;
        }

        private static bool InputAllowed()
        {
            if (GamePause.IsPaused) return false;
            MatchManager match = MatchManager.Instance;
            return match == null || match.Phase != MatchPhase.Ended;
        }

        private bool TryEventToWorld(PointerEventData e, out Vector3 world)
        {
            world = default;
            if (!RectTransformUtility.ScreenPointToLocalPointInRectangle(mapRect, e.position, e.pressEventCamera, out Vector2 local))
                return false;
            // Начало координат в центре карты: учитываем pivot на случай иной настройки.
            Rect r = mapRect.rect;
            local -= r.center;
            world = MapToWorld(local);
            return true;
        }

        private void MoveCamera(Vector3 world)
        {
            if (cameraController == null) FindCamera();
            if (cameraController != null) cameraController.CenterOn(world);
        }

        private void OrderMove(Vector3 world)
        {
            MatchManager match = MatchManager.Instance;
            Unit hero = match != null ? match.LocalHero : null;
            if (hero == null || !hero.IsAlive)
                return;
            if (hero != orderHero)
            {
                orderHero = hero;
                orderController = hero.GetComponent<HeroController>();
            }
            if (orderController == null)
                return;
            // Высота рельефа в точке: луч сверху (деревья и постройки — не беда, NavMesh найдёт ближайший проход).
            if (Physics.Raycast(new Vector3(world.x, BackgroundCameraHeight, world.z), Vector3.down, out RaycastHit ground,
                    BackgroundCameraHeight * 2f, ~0, QueryTriggerInteraction.Ignore))
                world.y = ground.point.y;
            if (!NavMesh.SamplePosition(world, out NavMeshHit hit, moveSampleRadius, NavMesh.AllAreas))
                return;
            PlayerCommands.Move(hit.position);
            pings.ShowMoveMarker(hit.position, moveColor);
        }

        private void TryPing(Vector3 world)
        {
            float now = Time.unscaledTime;
            if (now < nextPingTime)
                return;
            nextPingTime = now + pingCooldown;
            pings.ShowPing(world, pingColor);
            Pinged?.Invoke(world);
        }

        // ---------------- Фон ----------------

        /// <summary>
        /// Снимок карты сверху (ортографическая камера, один кадр) в текстуру — работает и в сборке,
        /// повторяет Last Stand ▸ Map ▸ Render Overview Image. Юниты (кроме построек) на время снимка скрыты.
        /// </summary>
        private Texture2D RenderBackground(Rect bounds)
        {
            int size = Mathf.Clamp(backgroundResolution, 64, 2048);
            var renderers = new List<Renderer>(256);
            var previous = new List<bool>(256);
            var buffer = new List<Renderer>(16);
            IReadOnlyList<Unit> units = UnitRegistry.All;
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u == null || u.IsStructure) continue;
                u.GetComponentsInChildren(true, buffer);
                for (int k = 0; k < buffer.Count; k++)
                {
                    renderers.Add(buffer[k]);
                    previous.Add(buffer[k].forceRenderingOff);
                    buffer[k].forceRenderingOff = true;
                }
            }

            bool fogSetting = RenderSettings.fog;
            var cameraObject = new GameObject("Minimap Background Camera");
            var rt = new RenderTexture(size, size, 24, RenderTextureFormat.ARGB32) { name = "MinimapBackgroundRT" };
            RenderTexture previousActive = RenderTexture.active;
            Texture2D result = null;
            try
            {
                RenderSettings.fog = false;
                var cam = cameraObject.AddComponent<Camera>();
                cam.orthographic = true;
                cam.orthographicSize = Mathf.Max(bounds.width, bounds.height) * 0.5f;
                cam.aspect = 1f;
                cam.nearClipPlane = 1f;
                cam.farClipPlane = BackgroundCameraHeight * 2f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
                int uiLayer = LayerMask.NameToLayer("UI");
                if (uiLayer >= 0) cam.cullingMask = ~(1 << uiLayer);
                cam.targetTexture = rt;
                var data = cam.GetUniversalAdditionalCameraData();
                if (data != null)
                {
                    data.renderPostProcessing = false;
                    data.antialiasing = AntialiasingMode.None;
                    // Шейдеру воды нужны текстуры глубины и цвета, как у игровой камеры.
                    data.requiresDepthOption = CameraOverrideOption.On;
                    data.requiresColorOption = CameraOverrideOption.On;
                }
                cameraObject.transform.SetPositionAndRotation(
                    new Vector3(bounds.center.x, BackgroundCameraHeight, bounds.center.y), Quaternion.Euler(90f, 0f, 0f));
                cam.Render();
                cam.enabled = false;
                cam.targetTexture = null;

                RenderTexture.active = rt;
                result = new Texture2D(size, size, TextureFormat.RGBA32, true, false)
                {
                    name = "MinimapBackground",
                    filterMode = FilterMode.Trilinear,
                    wrapMode = TextureWrapMode.Clamp
                };
                result.ReadPixels(new Rect(0f, 0f, size, size), 0, 0);
                result.Apply(true, true);
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[Minimap] Не удалось снять карту сверху для фона миникарты: {ex.Message}", this);
                if (result != null) Destroy(result);
                result = null;
            }
            finally
            {
                RenderTexture.active = previousActive;
                RenderSettings.fog = fogSetting;
                for (int i = 0; i < renderers.Count; i++)
                    if (renderers[i] != null)
                        renderers[i].forceRenderingOff = previous[i];
                DestroyImmediate(cameraObject);
                rt.Release();
                Destroy(rt);
            }
            return result;
        }

        // ---------------- Построение ----------------

        private static RectTransform Child(string name, RectTransform parent)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.offsetMin = rt.offsetMax = Vector2.zero;
            return rt;
        }
    }
}
