using UnityEngine;
using UnityEngine.UI;

namespace LastStand.UI.Minimap
{
    /// <summary>
    /// Контур области, которую видит игровая камера: замкнутая ломаная из четырёх точек
    /// (трапеция проекции углов экрана на землю). Координаты — локальные в прямоугольнике графики,
    /// начало в центре (pivot 0.5). Сетка перестраивается только при изменении точек.
    /// </summary>
    [RequireComponent(typeof(CanvasRenderer))]
    public sealed class MinimapViewOutline : MaskableGraphic
    {
        private const float MoveEpsilon = 0.05f;

        [Tooltip("Толщина линии, пикс. холста.")]
        [SerializeField] private float thickness = 1.5f;

        private readonly Vector2[] points = new Vector2[4];
        private bool hasPoints;

        /// <summary>Толщина линии, пикс. холста.</summary>
        public float Thickness
        {
            get => thickness;
            set
            {
                value = Mathf.Max(0.1f, value);
                if (Mathf.Approximately(value, thickness)) return;
                thickness = value;
                SetVerticesDirty();
            }
        }

        /// <summary>Задать четыре угла контура (по порядку обхода).</summary>
        public void SetPoints(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            if (hasPoints && Near(points[0], a) && Near(points[1], b) && Near(points[2], c) && Near(points[3], d))
                return;
            points[0] = a;
            points[1] = b;
            points[2] = c;
            points[3] = d;
            hasPoints = true;
            SetVerticesDirty();
        }

        /// <summary>Скрыть контур (нет камеры).</summary>
        public void ClearPoints()
        {
            if (!hasPoints) return;
            hasPoints = false;
            SetVerticesDirty();
        }

        private static bool Near(Vector2 a, Vector2 b) =>
            Mathf.Abs(a.x - b.x) < MoveEpsilon && Mathf.Abs(a.y - b.y) < MoveEpsilon;

        protected override void OnPopulateMesh(VertexHelper vh)
        {
            vh.Clear();
            if (!hasPoints) return;
            Color32 c = color;
            for (int i = 0; i < 4; i++)
                AddSegment(vh, points[i], points[(i + 1) & 3], c);
        }

        private void AddSegment(VertexHelper vh, Vector2 a, Vector2 b, Color32 c)
        {
            Vector2 dir = b - a;
            float length = dir.magnitude;
            if (length < 1e-3f) return;
            dir /= length;
            float h = thickness * 0.5f;
            Vector2 normal = new Vector2(-dir.y, dir.x) * h;
            Vector2 extend = dir * h; // продлеваем концы, чтобы углы были закрыты

            int start = vh.currentVertCount;
            vh.AddVert(a - extend - normal, c, Vector4.zero);
            vh.AddVert(a - extend + normal, c, Vector4.zero);
            vh.AddVert(b + extend + normal, c, Vector4.zero);
            vh.AddVert(b + extend - normal, c, Vector4.zero);
            vh.AddTriangle(start, start + 1, start + 2);
            vh.AddTriangle(start + 2, start + 3, start);
        }
    }
}
