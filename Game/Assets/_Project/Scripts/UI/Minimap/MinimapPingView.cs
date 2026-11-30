using UnityEngine;
using UnityEngine.UI;

namespace LastStand.UI.Minimap
{
    /// <summary>
    /// Отметки на миникарте и на экране: пинги (Alt + ЛКМ по миникарте, мигающее кольцо 3 с,
    /// до 4 одновременно) и короткая отметка приказа движения (ПКМ по миникарте).
    /// Экранная отметка пинга проецируется камерой каждый кадр, как полоски здоровья.
    /// Создаётся и обновляется из <see cref="MinimapView"/>; объекты заранее созданы, без аллокаций в кадре.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MinimapPingView : MonoBehaviour
    {
        private const int MaxPings = 4;
        private const float PingLife = 3f;
        private const float MoveLife = 0.7f;
        private const float PulsePeriod = 0.6f;
        private const float FadeTime = 0.5f;
        private const float MapRingSize = 24f;   // при миникарте 272 пикс.
        private const float MapDotSize = 7f;
        private const float WorldRingSize = 64f;
        private const float WorldDotSize = 14f;
        private const float WorldLift = 1f;

        private sealed class Marker
        {
            public RectTransform MapRoot;
            public Image MapRing;
            public Image MapDot;
            public RectTransform WorldRoot;
            public Image WorldRing;
            public Image WorldDot;
            public Vector3 World;
            public Color Color;
            public float Age;
            public float Life;
            public bool Active;
        }

        private readonly Marker[] pings = new Marker[MaxPings];
        private Marker moveMarker;

        private MinimapView view;
        private Canvas canvas;
        private RectTransform screenRoot;
        private float shownScale = -1f;

        /// <summary>Создать отметки. screenLayer — растянутый на весь холст слой этого компонента.</summary>
        internal void Initialize(MinimapView owner, Canvas rootCanvas, RectTransform mapLayer, MinimapSprites sprites)
        {
            view = owner;
            canvas = rootCanvas;
            screenRoot = (RectTransform)transform;
            for (int i = 0; i < MaxPings; i++)
                pings[i] = CreateMarker("Ping" + i, mapLayer, sprites, true);
            moveMarker = CreateMarker("MoveOrder", mapLayer, sprites, false);
        }

        /// <summary>Пинг в точке мира: мигающая отметка на миникарте и на экране.</summary>
        internal void ShowPing(Vector3 world, Color color)
        {
            Marker slot = null;
            float oldest = -1f;
            for (int i = 0; i < pings.Length; i++)
            {
                Marker m = pings[i];
                if (!m.Active) { slot = m; break; }
                if (m.Age > oldest) { oldest = m.Age; slot = m; }
            }
            Begin(slot, world, color, PingLife);
        }

        /// <summary>Короткая отметка приказа движения на миникарте.</summary>
        internal void ShowMoveMarker(Vector3 world, Color color) => Begin(moveMarker, world, color, MoveLife);

        private void Begin(Marker m, Vector3 world, Color color, float life)
        {
            if (m == null) return;
            m.World = world;
            m.Color = color;
            m.Age = 0f;
            m.Life = life;
            m.Active = true;
            m.MapRoot.gameObject.SetActive(true);
            if (m.WorldRoot != null) m.WorldRoot.gameObject.SetActive(true);
            Animate(m, view.WorldToMap(world));
        }

        /// <summary>Обновить отметки (каждый кадр). scale — размер миникарты / 272.</summary>
        internal void Tick(float dt, float scale, Camera worldCamera)
        {
            bool resized = !Mathf.Approximately(scale, shownScale);
            shownScale = scale;
            for (int i = 0; i < pings.Length; i++)
                TickMarker(pings[i], dt, scale, resized, worldCamera);
            TickMarker(moveMarker, dt, scale, resized, null);
        }

        private void TickMarker(Marker m, float dt, float scale, bool resized, Camera worldCamera)
        {
            if (m == null) return;
            if (resized)
            {
                m.MapRing.rectTransform.sizeDelta = Vector2.one * (MapRingSize * scale);
                m.MapDot.rectTransform.sizeDelta = Vector2.one * (MapDotSize * scale);
            }
            if (!m.Active) return;

            m.Age += dt;
            if (m.Age >= m.Life)
            {
                m.Active = false;
                m.MapRoot.gameObject.SetActive(false);
                if (m.WorldRoot != null) m.WorldRoot.gameObject.SetActive(false);
                return;
            }

            Animate(m, view.WorldToMap(m.World));
            if (m.WorldRoot != null)
                PlaceOnScreen(m, worldCamera);
        }

        private static void Animate(Marker m, Vector2 mapPosition)
        {
            m.MapRoot.anchoredPosition = mapPosition;
            float fade = Mathf.Clamp01((m.Life - m.Age) / FadeTime);
            float phase = Mathf.Repeat(m.Age, PulsePeriod) / PulsePeriod;

            float ringScale = 0.6f + 0.9f * phase;
            Color ring = m.Color;
            ring.a = (1f - phase) * fade;
            Color dot = m.Color;
            dot.a = (0.55f + 0.45f * Mathf.Abs(Mathf.Cos(m.Age * Mathf.PI / PulsePeriod))) * fade;

            m.MapRing.rectTransform.localScale = new Vector3(ringScale, ringScale, 1f);
            m.MapRing.color = ring;
            m.MapDot.color = dot;
            if (m.WorldRing != null)
            {
                m.WorldRing.rectTransform.localScale = new Vector3(ringScale, ringScale, 1f);
                m.WorldRing.color = ring;
                m.WorldDot.color = dot;
            }
        }

        private void PlaceOnScreen(Marker m, Camera worldCamera)
        {
            bool visible = false;
            if (worldCamera != null)
            {
                Vector3 screen = worldCamera.WorldToScreenPoint(m.World + Vector3.up * WorldLift);
                if (screen.z > 0f)
                {
                    Camera uiCamera = canvas.renderMode == RenderMode.ScreenSpaceOverlay ? null : canvas.worldCamera;
                    if (RectTransformUtility.ScreenPointToLocalPointInRectangle(screenRoot, screen, uiCamera, out Vector2 local))
                    {
                        Vector2 origin = new Vector2(screenRoot.rect.width * screenRoot.pivot.x, screenRoot.rect.height * screenRoot.pivot.y);
                        m.WorldRoot.anchoredPosition = local + origin;
                        visible = true;
                    }
                }
            }
            if (m.WorldRoot.gameObject.activeSelf != visible)
                m.WorldRoot.gameObject.SetActive(visible);
        }

        private Marker CreateMarker(string name, RectTransform mapLayer, MinimapSprites sprites, bool withWorld)
        {
            var m = new Marker();
            m.MapRoot = NewRect(name, mapLayer, new Vector2(0.5f, 0.5f), Vector2.zero);
            m.MapRing = NewImage("Ring", m.MapRoot, sprites.Ring, Vector2.one * MapRingSize);
            m.MapDot = NewImage("Dot", m.MapRoot, sprites.Disc, Vector2.one * MapDotSize);
            m.MapRoot.gameObject.SetActive(false);
            if (withWorld)
            {
                m.WorldRoot = NewRect(name, screenRoot, Vector2.zero, Vector2.zero);
                m.WorldRing = NewImage("Ring", m.WorldRoot, sprites.Ring, Vector2.one * WorldRingSize);
                m.WorldDot = NewImage("Dot", m.WorldRoot, sprites.Disc, Vector2.one * WorldDotSize);
                m.WorldRoot.gameObject.SetActive(false);
            }
            return m;
        }

        private static RectTransform NewRect(string name, Transform parent, Vector2 anchor, Vector2 size)
        {
            var go = new GameObject(name, typeof(RectTransform));
            var rt = (RectTransform)go.transform;
            rt.SetParent(parent, false);
            rt.anchorMin = rt.anchorMax = anchor;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = Vector2.zero;
            rt.sizeDelta = size;
            return rt;
        }

        private static Image NewImage(string name, Transform parent, Sprite sprite, Vector2 size)
        {
            RectTransform rt = NewRect(name, parent, new Vector2(0.5f, 0.5f), size);
            var image = rt.gameObject.AddComponent<Image>();
            image.sprite = sprite;
            image.raycastTarget = false;
            return image;
        }
    }
}
