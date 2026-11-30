using LastStand.Core;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.Rendering.Universal;

namespace LastStand.CameraControl
{
    /// <summary>
    /// Камера в стиле Dota 2: наклонный вид сверху, прокрутка краем экрана и стрелками,
    /// перетаскивание средней кнопкой мыши, зум колесом к курсору, Space — центр на герое.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MobaCameraController : MonoBehaviour
    {
        [Header("Цель")]
        [SerializeField] private Transform followTarget;
        [SerializeField] private bool centerOnTargetAtStart = true;

        [Header("Ракурс")]
        [SerializeField] private float yaw;
        [SerializeField] private float pitchNear = 50f;
        [SerializeField] private float pitchFar = 60f;

        [Header("Зум")]
        [SerializeField] private float distance = 34f;
        [SerializeField] private float minDistance = 18f;
        [SerializeField] private float maxDistance = 50f;
        [Tooltip("На сколько метров меняется дистанция за один щелчок колеса.")]
        [SerializeField] private float zoomStep = 4f;
        [Tooltip("Скорость зума, м/с. Движение равномерное, без разгона и торможения.")]
        [SerializeField] private float zoomSpeed = 60f;
        [Tooltip("Точка карты под курсором остаётся под курсором при зуме.")]
        [SerializeField] private bool zoomToCursor = true;

        [Header("Прокрутка")]
        [SerializeField] private float panSpeed = 1.1f;
        [SerializeField] private bool edgePan = true;
        [SerializeField] private float edgeSize = 12f;

        [Header("Границы (XZ)")]
        [SerializeField] private Vector2 boundsMin = new Vector2(-76f, -76f);
        [SerializeField] private Vector2 boundsMax = new Vector2(76f, 76f);
        [SerializeField] private float groundHeight = 2f;

        // Значение одного щелчка колеса в Input System на Windows.
        private const float ScrollNotch = 120f;

        private Vector3 focus;
        private float targetDistance;
        private Camera cam;
        private bool hasZoomAnchor;
        private Vector2 zoomAnchorScreen;
        // Перетаскивание средней кнопкой: точка карты, «прилипшая» к курсору.
        private bool hasDragGrab;
        private Vector3 dragGrabPoint;

        public Transform FollowTarget
        {
            get => followTarget;
            set => followTarget = value;
        }

        private void Awake()
        {
            cam = GetComponent<Camera>();
            RequestWaterTextures(cam);
        }

        /// <summary>
        /// Шейдеру воды нужны текстуры глубины и цвета сцены. Включаем их у игровой камеры
        /// независимо от выбранного профиля качества (в профиле Mobile они выключены).
        /// </summary>
        private static void RequestWaterTextures(Camera camera)
        {
            if (camera == null) return;
            var data = camera.GetUniversalAdditionalCameraData();
            if (data == null) return;
            data.requiresDepthOption = CameraOverrideOption.On;
            data.requiresColorOption = CameraOverrideOption.On;
        }

        private void Start()
        {
            if (cam == null)
            {
                cam = Camera.main;
                RequestWaterTextures(cam);
            }
            targetDistance = distance;
            focus = followTarget != null && centerOnTargetAtStart
                ? followTarget.position
                : ProjectToGround(transform.position, transform.forward);
            Apply(0f);
        }

        private void LateUpdate()
        {
            float dt = Time.unscaledDeltaTime;
            // На паузе камера стоит — колесо и края экрана заняты меню.
            Mouse mouse = GamePause.IsPaused ? null : Mouse.current;
            Keyboard keyboard = GamePause.IsPaused ? null : Keyboard.current;

            Vector2 move = Vector2.zero;
            if (keyboard != null)
            {
                if (KeyBindings.Held(GameAction.CameraLeft)) move.x -= 1f;
                if (KeyBindings.Held(GameAction.CameraRight)) move.x += 1f;
                if (KeyBindings.Held(GameAction.CameraDown)) move.y -= 1f;
                if (KeyBindings.Held(GameAction.CameraUp)) move.y += 1f;
            }

            if (mouse != null)
            {
                Vector2 p = mouse.position.ReadValue();
                bool inside = p.x >= 0f && p.y >= 0f && p.x <= Screen.width && p.y <= Screen.height;
                if (edgePan && GameSettings.EdgePan && Application.isFocused && inside && !mouse.middleButton.isPressed)
                {
                    if (p.x <= edgeSize) move.x -= 1f;
                    else if (p.x >= Screen.width - edgeSize) move.x += 1f;
                    if (p.y <= edgeSize) move.y -= 1f;
                    else if (p.y >= Screen.height - edgeSize) move.y += 1f;
                }

                if (mouse.middleButton.isPressed) DragUnderCursor(p);
                else hasDragGrab = false;

                float scroll = mouse.scroll.ReadValue().y;
                if (Mathf.Abs(scroll) > 0.01f)
                {
                    // Несколько щелчков за кадр — несколько шагов; одинаковый шаг на каждый щелчок.
                    float notches = Mathf.Max(1f, Mathf.Round(Mathf.Abs(scroll) / ScrollNotch));
                    targetDistance = Mathf.Clamp(targetDistance - Mathf.Sign(scroll) * zoomStep * notches, minDistance, maxDistance);
                }

                hasZoomAnchor = zoomToCursor && inside && Application.isFocused;
                zoomAnchorScreen = p;
            }
            else
            {
                hasZoomAnchor = false;
                hasDragGrab = false;
            }

            if (move.sqrMagnitude > 0f)
            {
                move = Vector2.ClampMagnitude(move, 1f);
                focus += Quaternion.Euler(0f, yaw, 0f) * new Vector3(move.x, 0f, move.y) * (panSpeed * GameSettings.CameraSpeed * distance * dt);
            }

            if (followTarget != null && keyboard != null && KeyBindings.Held(GameAction.CenterCamera))
            {
                focus = followTarget.position;
                hasDragGrab = false; // захват берём заново от нового положения камеры
            }

            Apply(dt);
        }

        /// <summary>Мгновенно ставит фокус камеры в указанную точку мира.</summary>
        public void CenterOn(Vector3 worldPosition)
        {
            focus = worldPosition;
            hasDragGrab = false;
        }

        /// <summary>Высота плоскости земли, по которой камера считает фокус и лучи курсора, м.</summary>
        public float GroundHeight => groundHeight;

        /// <summary>
        /// Точки пересечения лучей из 4 углов экрана с плоскостью земли (порядок: низ-лево, низ-право, верх-право, верх-лево).
        /// Луч, не пересекающий плоскость, ограничивается farClipPlane. false — нет камеры. Массив длиной ≥ 4, без аллокаций.
        /// </summary>
        public bool TryGetGroundViewCorners(Vector3[] corners)
        {
            if (cam == null || corners == null || corners.Length < 4)
                return false;
            Rect r = cam.pixelRect;
            for (int i = 0; i < 4; i++)
            {
                Vector2 screen = new Vector2(i == 1 || i == 2 ? r.xMax : r.xMin, i >= 2 ? r.yMax : r.yMin);
                if (TryGroundUnderScreen(screen, out Vector3 point)
                    && (point - transform.position).sqrMagnitude <= cam.farClipPlane * cam.farClipPlane)
                {
                    corners[i] = point;
                    continue;
                }
                // Луч уходит за горизонт или дальше дальней плоскости — берём точку на farClipPlane над землёй.
                Ray ray = cam.ScreenPointToRay(screen);
                Vector3 far = ray.origin + ray.direction * cam.farClipPlane;
                far.y = groundHeight;
                corners[i] = far;
            }
            return true;
        }

        /// <summary>
        /// Перетаскивание карты «как в картах»: точка земли, взятая под курсором при нажатии,
        /// остаётся под курсором. Земля — горизонтальная плоскость groundHeight, поэтому сдвиг
        /// фокуса на (захват − текущая) даёт точное совпадение за один шаг, без сглаживания.
        /// </summary>
        private void DragUnderCursor(Vector2 screen)
        {
            if (cam == null) return;
            // Камера должна стоять ровно по текущему фокусу (его могли сменить извне).
            ApplyPose();
            if (!TryGroundUnderScreen(screen, out Vector3 current))
                return; // луч выше горизонта — пропускаем кадр, захват сохраняем

            if (!hasDragGrab)
            {
                dragGrabPoint = current;
                hasDragGrab = true;
                return;
            }

            Vector3 wanted = focus + (dragGrabPoint - current);
            focus = wanted;
            ApplyPose();
            // Упёрлись в границу — камера стоит на краю, а захват переносим под курсор,
            // чтобы обратное движение сразу двигало карту.
            if (!Mathf.Approximately(focus.x, wanted.x) || !Mathf.Approximately(focus.z, wanted.z))
            {
                if (TryGroundUnderScreen(screen, out Vector3 regrab)) dragGrabPoint = regrab;
            }
        }

        private void Apply(float dt)
        {
            float newDistance = dt > 0f
                ? Mathf.MoveTowards(distance, targetDistance, zoomSpeed * dt)
                : targetDistance;

            bool zooming = !Mathf.Approximately(newDistance, distance);
            if (zooming && hasZoomAnchor && cam != null && TryGroundUnderScreen(zoomAnchorScreen, out Vector3 before))
            {
                distance = newDistance;
                ApplyPose();
                // Сдвигаем фокус так, чтобы точка карты под курсором вернулась под курсор.
                if (TryGroundUnderScreen(zoomAnchorScreen, out Vector3 after))
                {
                    focus += before - after;
                    ApplyPose();
                }
                return;
            }

            distance = newDistance;
            ApplyPose();
        }

        private void ApplyPose()
        {
            focus.x = Mathf.Clamp(focus.x, boundsMin.x, boundsMax.x);
            focus.z = Mathf.Clamp(focus.z, boundsMin.y, boundsMax.y);
            focus.y = groundHeight;

            float t = Mathf.InverseLerp(minDistance, maxDistance, distance);
            Quaternion rot = Quaternion.Euler(Mathf.Lerp(pitchNear, pitchFar, t), yaw, 0f);
            transform.SetPositionAndRotation(focus - rot * Vector3.forward * distance, rot);
        }

        /// <summary>Точка на плоскости земли под заданной точкой экрана при текущем положении камеры.</summary>
        private bool TryGroundUnderScreen(Vector2 screen, out Vector3 point)
        {
            Ray ray = cam.ScreenPointToRay(screen);
            point = default;
            if (ray.direction.y > -0.0001f) return false;
            float k = (groundHeight - ray.origin.y) / ray.direction.y;
            if (k < 0f) return false;
            point = ray.origin + ray.direction * k;
            return true;
        }

        private Vector3 ProjectToGround(Vector3 origin, Vector3 dir)
        {
            if (Mathf.Abs(dir.y) < 0.01f)
                return new Vector3(origin.x, groundHeight, origin.z);
            float k = (groundHeight - origin.y) / dir.y;
            return origin + dir * Mathf.Max(0f, k);
        }
    }
}
