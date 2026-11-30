using LastStand.Core;
using LastStand.Vision;
using UnityEngine;

namespace LastStand.Controls
{
    /// <summary>
    /// Выбор юнита под курсором в экранных координатах, как в Dota 2.
    /// Хитбокс — проекция габаритов модели (<see cref="Unit.ModelBounds"/>) на экран плюс полоска здоровья,
    /// с запасом и минимальным размером в пикселях, чтобы мелкие и далёкие юниты легко выбирались при любом зуме.
    /// При перекрытии побеждают герои и крипы (а не постройка за ними), затем — тот, к чьему центру курсор ближе.
    /// </summary>
    public static class UnitPicker
    {
        /// <summary>Размеры заданы для экрана высотой 1080 px и масштабируются под разрешение.</summary>
        private const float ReferenceHeight = 1080f;
        private const float Padding = 8f;
        private const float StructurePadding = 4f;
        private const float BarReach = 10f;
        private static readonly Vector2 MinHeroSize = new Vector2(46f, 74f);
        private static readonly Vector2 MinCreepSize = new Vector2(38f, 54f);

        public static Unit Pick(Camera camera, Vector2 screenPoint, Unit ignore = null)
        {
            Unit best = null;
            int bestTier = int.MaxValue;
            float bestScore = float.MaxValue;
            var units = UnitRegistry.All;
            for (int i = 0; i < units.Count; i++)
            {
                Unit u = units[i];
                if (u == ignore || !u.IsAlive || !FogOfWar.CanPlayerSee(u))
                    continue;
                if (!TryGetScreenRect(camera, u, out Rect rect) || !rect.Contains(screenPoint))
                    continue;

                int tier = u.IsStructure ? 1 : 0;
                Vector2 d = screenPoint - rect.center;
                float nx = d.x / Mathf.Max(1f, rect.width * 0.5f);
                float ny = d.y / Mathf.Max(1f, rect.height * 0.5f);
                float score = nx * nx + ny * ny;
                if (tier < bestTier || (tier == bestTier && score < bestScore))
                {
                    best = u;
                    bestTier = tier;
                    bestScore = score;
                }
            }
            return best;
        }

        /// <summary>Экранный прямоугольник хитбокса юнита. false — юнит за камерой.</summary>
        public static bool TryGetScreenRect(Camera camera, Unit unit, out Rect rect)
        {
            rect = default;
            Bounds b = unit.ModelBounds;
            Matrix4x4 m = unit.transform.localToWorldMatrix;
            Vector3 c = b.center, e = b.extents;
            Vector2 min = new Vector2(float.MaxValue, float.MaxValue);
            Vector2 max = new Vector2(float.MinValue, float.MinValue);

            for (int k = 0; k < 8; k++)
            {
                var corner = new Vector3(
                    c.x + ((k & 1) == 0 ? -e.x : e.x),
                    c.y + ((k & 2) == 0 ? -e.y : e.y),
                    c.z + ((k & 4) == 0 ? -e.z : e.z));
                Vector3 s = camera.WorldToScreenPoint(m.MultiplyPoint3x4(corner));
                if (s.z <= 0f)
                    return false;
                min = Vector2.Min(min, s);
                max = Vector2.Max(max, s);
            }

            float scale = Screen.height / ReferenceHeight;

            // Клик по полоске здоровья тоже выбирает юнита.
            Vector3 bar = camera.WorldToScreenPoint(unit.Position + Vector3.up * unit.BarHeight);
            if (bar.z > 0f)
                max.y = Mathf.Max(max.y, bar.y + BarReach * scale);

            // Запас и минимальный размер (мелкие крипы при максимальном отдалении).
            float pad = (unit.IsStructure ? StructurePadding : Padding) * scale;
            min -= new Vector2(pad, pad);
            max += new Vector2(pad, pad);
            if (!unit.IsStructure)
            {
                Vector2 minSize = (unit.IsHero ? MinHeroSize : MinCreepSize) * scale;
                Vector2 center = (min + max) * 0.5f;
                Vector2 half = Vector2.Max((max - min) * 0.5f, minSize * 0.5f);
                // Растягиваем от земли вверх, чтобы хитбокс не уходил под ноги юнита.
                float bottom = min.y;
                min = new Vector2(center.x - half.x, bottom);
                max = new Vector2(center.x + half.x, Mathf.Max(max.y, bottom + half.y * 2f));
            }

            rect = Rect.MinMaxRect(min.x, min.y, max.x, max.y);
            return true;
        }
    }
}
