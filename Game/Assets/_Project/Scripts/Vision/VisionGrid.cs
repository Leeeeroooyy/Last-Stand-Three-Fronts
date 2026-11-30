using System;
using UnityEngine;

namespace LastStand.Vision
{
    /// <summary>
    /// Сетка видимости одной команды: «видно сейчас» и «когда-либо разведано».
    /// Клетка (i, j): i — вдоль +X, j — вдоль +Z, индекс j * resolution + i. Строка 0 — край −Z.
    /// Обычный класс без аллокаций в тике (таблицы кругов строятся один раз на радиус).
    /// </summary>
    internal sealed class VisionGrid
    {
        private readonly int resolution;
        private readonly float xMin;
        private readonly float zMin;
        private readonly float cellsPerMeterX;
        private readonly float cellsPerMeterZ;
        private readonly byte[] visible;
        private readonly byte[] explored;

        // spans[r][dy] — половина ширины круга радиуса r клеток на строке со смещением dy от центра.
        private int[][] spans = new int[0][];

        public VisionGrid(int resolution, Rect worldBounds)
        {
            this.resolution = resolution;
            xMin = worldBounds.xMin;
            zMin = worldBounds.yMin;
            cellsPerMeterX = resolution / worldBounds.width;
            cellsPerMeterZ = resolution / worldBounds.height;
            visible = new byte[resolution * resolution];
            explored = new byte[resolution * resolution];
        }

        public int Resolution => resolution;

        /// <summary>1 — клетка видна сейчас (по последнему тику).</summary>
        public byte[] VisibleCells => visible;

        /// <summary>1 — клетка когда-либо была видна.</summary>
        public byte[] ExploredCells => explored;

        public void Clear() => Array.Clear(visible, 0, visible.Length);

        public bool IsVisible(int index) => visible[index] != 0;

        public bool IsExplored(int index) => explored[index] != 0;

        /// <summary>Индекс клетки точки. false — точка вне сетки.</summary>
        public bool TryGetIndex(Vector3 worldPosition, out int index)
        {
            float fx = (worldPosition.x - xMin) * cellsPerMeterX;
            float fz = (worldPosition.z - zMin) * cellsPerMeterZ;
            if (fx < 0f || fz < 0f || fx >= resolution || fz >= resolution)
            {
                index = -1;
                return false;
            }
            index = (int)fz * resolution + (int)fx;
            return true;
        }

        /// <summary>Радиус в клетках для радиуса обзора в метрах.</summary>
        public int RadiusInCells(float radius) =>
            Mathf.Max(0, Mathf.RoundToInt(radius * Mathf.Max(cellsPerMeterX, cellsPerMeterZ)));

        /// <summary>Заранее строит таблицы кругов до заданного радиуса (в клетках).</summary>
        public void EnsureSpans(int maxRadiusCells)
        {
            if (maxRadiusCells < spans.Length)
                return;
            // Ограничение сверху: круг больше всей сетки не нужен.
            maxRadiusCells = Mathf.Min(maxRadiusCells, resolution * 2);
            var grown = new int[maxRadiusCells + 1][];
            Array.Copy(spans, grown, spans.Length);
            for (int r = spans.Length; r <= maxRadiusCells; r++)
            {
                var row = new int[r + 1];
                float r2 = (r + 0.5f) * (r + 0.5f);
                for (int dy = 0; dy <= r; dy++)
                    row[dy] = Mathf.FloorToInt(Mathf.Sqrt(Mathf.Max(0f, r2 - dy * dy)));
                grown[r] = row;
            }
            spans = grown;
        }

        /// <summary>Отмечает видимым круг клеток вокруг точки.</summary>
        public void StampDisc(Vector3 center, float radius)
        {
            int r = RadiusInCells(radius);
            if (r >= spans.Length)
                EnsureSpans(r); // один раз на новый радиус, не каждый тик
            r = Mathf.Min(r, spans.Length - 1);
            int[] row = spans[r];

            int ci = Mathf.FloorToInt((center.x - xMin) * cellsPerMeterX);
            int cj = Mathf.FloorToInt((center.z - zMin) * cellsPerMeterZ);
            int jMin = Mathf.Max(0, cj - r);
            int jMax = Mathf.Min(resolution - 1, cj + r);
            for (int j = jMin; j <= jMax; j++)
            {
                int dy = j - cj;
                int half = row[dy < 0 ? -dy : dy];
                int iMin = Mathf.Max(0, ci - half);
                int iMax = Mathf.Min(resolution - 1, ci + half);
                int rowStart = j * resolution;
                for (int i = iMin; i <= iMax; i++)
                    visible[rowStart + i] = 1;
            }
        }

        /// <summary>explored |= visible.</summary>
        public void MergeExplored()
        {
            for (int k = 0; k < visible.Length; k++)
                if (visible[k] != 0)
                    explored[k] = 1;
        }
    }
}
