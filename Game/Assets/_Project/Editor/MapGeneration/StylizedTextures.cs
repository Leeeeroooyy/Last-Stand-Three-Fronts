using UnityEngine;

namespace LastStand.EditorTools.MapGeneration
{
    /// <summary>
    /// Генератор бесшовных стилизованных текстур в палитре игры: крупные «мазки», мягкие фаски, без фотошума —
    /// чтобы поверхности совпадали по стилю с low-poly моделями (KayKit, Quaternius, Kenney).
    /// Цветные текстуры — для террейна; «светлые» (около белого) — для построек, цвет даёт материал.
    /// Все узоры периодичны по размеру текстуры, поэтому текстуры тайлятся без швов.
    /// </summary>
    public static class StylizedTextures
    {
        public const int Size = 512;

        // =====================================================================
        // Террейн

        /// <summary>Трава: пятна-«кочки» светлее и темнее основы, короткие штрихи травинок.</summary>
        public static Texture2D Grass(Color a, Color b, int seed, float blades = 1f)
        {
            return Generate((u, v, x, y) =>
            {
                float n = Fbm(u, v, 4, 4, seed);
                Color c = Color.Lerp(a, b, n);
                // Кочки: мягкие пятна разного тона.
                Cell(u, v, 7, seed + 5, out float d, out float r);
                float clump = 1f - Mathf.SmoothStep(0.15f, 0.5f, d);
                c = Color.Lerp(c, r > 0.5f ? Lighten(b, 0.12f) : Darken(a, 0.12f), clump * 0.45f);
                // Травинки: короткие вертикальные штрихи.
                float stroke = Strokes(u, v, 46, seed + 9);
                c = Color.Lerp(c, stroke > 0 ? Lighten(b, 0.18f) : Darken(a, 0.18f), Mathf.Abs(stroke) * 0.35f * blades);
                return c;
            });
        }

        /// <summary>Дорожная земля: тёплая основа и галька с бликом сверху и тенью снизу.</summary>
        public static Texture2D Dirt(Color a, Color b, int seed)
        {
            return Generate((u, v, x, y) =>
            {
                Color c = Color.Lerp(a, b, Fbm(u, v, 4, 4, seed));
                c = Pebbles(c, u, v, 12, seed + 3, 0.22f, Lighten(b, 0.15f), 0.55f);
                c = Pebbles(c, u, v, 26, seed + 7, 0.14f, Darken(a, 0.05f), 0.35f);
                return c;
            });
        }

        /// <summary>Речной песок: мягкая рябь и редкие камешки.</summary>
        public static Texture2D Sand(Color a, Color b, int seed)
        {
            return Generate((u, v, x, y) =>
            {
                Color c = Color.Lerp(a, b, Fbm(u, v, 4, 3, seed));
                float warp = Fbm(u, v, 3, 2, seed + 4) * 0.35f;
                float ripple = Mathf.Sin((v + warp) * Mathf.PI * 2f * 7f);
                c = Color.Lerp(c, ripple > 0 ? Lighten(b, 0.08f) : Darken(a, 0.06f), Mathf.Abs(ripple) * 0.35f);
                return Pebbles(c, u, v, 9, seed + 11, 0.12f, Darken(a, 0.12f), 0.5f);
            });
        }

        /// <summary>Каменные плиты площади: смещённые ряды, фаска, тёмный шов, трещины на части плит.</summary>
        public static Texture2D Tiles(Color a, Color b, int seed)
        {
            return Generate((u, v, x, y) => TileColor(u, v, a, b, 4, 4, seed, 0.06f, true));
        }

        /// <summary>Скалы: слои породы, волнистые по шуму, и вертикальные трещины.</summary>
        public static Texture2D Cliff(Color a, Color b, int seed)
        {
            return Generate((u, v, x, y) =>
            {
                float layer = v * 8f + Fbm(u, v, 3, 3, seed) * 1.6f;
                float band = Hash(Mathf.FloorToInt(layer) & 7, 0, seed);
                Color c = Color.Lerp(a, b, band * 0.7f + Fbm(u, v, 8, 3, seed + 2) * 0.3f);
                float edge = layer - Mathf.Floor(layer);
                if (edge < 0.08f) c = Darken(c, 0.25f);
                else if (edge < 0.16f) c = Lighten(c, 0.08f);
                float crack = Mathf.Abs(Fbm(u * 1f, v, 6, 3, seed + 6) - 0.5f);
                if (crack < 0.012f) c = Darken(c, 0.3f);
                return c;
            });
        }

        // =====================================================================
        // Постройки (светлые, тонируются цветом материала)

        /// <summary>Кладка из блоков с фаской — стены построек.</summary>
        public static Texture2D Blocks(int seed) =>
            Generate((u, v, x, y) => TileColor(u, v, new Color(0.8f, 0.8f, 0.8f), Color.white, 3, 5, seed, 0.05f, false));

        /// <summary>Черепица-«чешуя» для крыш.</summary>
        public static Texture2D Shingles(int seed)
        {
            return Generate((u, v, x, y) =>
            {
                const int rows = 8, cols = 8;
                float rv = v * rows;
                int row = Mathf.FloorToInt(rv);
                float cu = u * cols + ((row & 1) == 1 ? 0.5f : 0f);
                float fu = cu - Mathf.Floor(cu) - 0.5f;
                float fv = rv - row;
                // Нижний край чешуйки — дуга.
                float arc = Mathf.Sqrt(Mathf.Max(0f, 0.25f - fu * fu)) * 0.9f;
                float shade = Mathf.Lerp(0.78f, 1f, fv);
                if (fv < 0.5f - arc * 0.9f) shade *= 0.8f;
                shade *= 0.92f + Hash(Mathf.FloorToInt(cu), row, seed) * 0.12f;
                float g = Mathf.Clamp01(shade);
                return new Color(g, g, g);
            });
        }

        /// <summary>Доски с волокнами и зазорами.</summary>
        public static Texture2D Planks(int seed)
        {
            return Generate((u, v, x, y) =>
            {
                const int planks = 6;
                float pu = u * planks;
                int plank = Mathf.FloorToInt(pu);
                float fu = pu - plank;
                float grain = Fbm(u * 1f, v, 32, 2, seed + plank) * 0.5f + Fbm(u, v, 4, 2, seed + 3) * 0.5f;
                float g = 0.78f + grain * 0.22f;
                g *= 0.92f + Hash(plank, 0, seed) * 0.12f;
                if (fu < 0.05f || fu > 0.95f) g *= 0.6f;
                float knot = Fbm(u, v, 12, 1, seed + 21);
                if (knot > 0.82f) g *= 0.85f;
                return new Color(g, g, g);
            });
        }

        /// <summary>Металл отделки: мягкие горизонтальные «шлифованные» полосы.</summary>
        public static Texture2D Metal(int seed)
        {
            return Generate((u, v, x, y) =>
            {
                float brushed = Fbm(u, v * 1f, 2, 3, seed) * 0.6f + Fbm(u, v, 64, 1, seed + 1) * 0.4f;
                float band = Mathf.Sin(v * Mathf.PI * 2f * 4f) * 0.5f + 0.5f;
                float g = 0.86f + brushed * 0.1f + band * 0.04f;
                return new Color(g, g, g);
            });
        }

        // =====================================================================
        // Узоры

        private static Color TileColor(float u, float v, Color a, Color b, int rows, int cols, int seed, float grout, bool cracks)
        {
            float cv = v * rows;
            int row = Mathf.FloorToInt(cv);
            float cu = u * cols + ((row & 1) == 1 ? 0.5f : 0f);
            int col = Mathf.FloorToInt(cu);
            float fu = cu - col, fv = cv - row;
            int wrappedCol = ((col % cols) + cols) % cols;

            float tone = Hash(wrappedCol, row, seed);
            Color c = Color.Lerp(a, b, 0.35f + tone * 0.5f);
            c = Color.Lerp(c, Darken(c, 0.1f), Fbm(u, v, 8, 3, seed + 1) * 0.5f);

            float edge = Mathf.Min(Mathf.Min(fu, 1f - fu), Mathf.Min(fv, 1f - fv));
            if (edge < grout)
                return Darken(c, 0.38f);
            // Фаска: верх и левый край светлее, низ и правый — темнее.
            float bevel = grout * 2.2f;
            if (fv > 1f - bevel || fu < bevel) c = Lighten(c, 0.1f);
            else if (fv < bevel || fu > 1f - bevel) c = Darken(c, 0.12f);

            if (cracks && Hash(wrappedCol, row, seed + 3) > 0.7f)
            {
                float line = Mathf.Abs((fu - 0.5f) * 0.7f - (fv - 0.5f) + (Hash(wrappedCol, row, seed + 4) - 0.5f) * 0.4f);
                if (line < 0.012f && edge > grout * 2f) c = Darken(c, 0.3f);
            }
            return c;
        }

        /// <summary>Галька: эллипсы со светлым верхом и тенью снизу. density — доля ячеек с камешком.</summary>
        private static Color Pebbles(Color c, float u, float v, int cells, int seed, float size, Color tint, float density)
        {
            float gu = u * cells, gv = v * cells;
            int cx = Mathf.FloorToInt(gu), cy = Mathf.FloorToInt(gv);
            for (int oy = -1; oy <= 1; oy++)
            for (int ox = -1; ox <= 1; ox++)
            {
                int ix = cx + ox, iy = cy + oy;
                int wx = ((ix % cells) + cells) % cells, wy = ((iy % cells) + cells) % cells;
                if (Hash(wx, wy, seed + 1) > density) continue;
                float px = ix + Hash(wx, wy, seed + 2), py = iy + Hash(wx, wy, seed + 3);
                float r = size * (0.6f + Hash(wx, wy, seed + 4) * 0.8f);
                float dx = (gu - px) / r, dy = (gv - py) / (r * 0.75f);
                float d = dx * dx + dy * dy;
                if (d < 1f)
                {
                    Color p = Color.Lerp(tint, Lighten(tint, 0.15f), Mathf.Clamp01(dy * 0.5f + 0.5f));
                    return d > 0.75f ? Darken(p, 0.2f) : p;
                }
                // Тень под камешком.
                float sy = (gv - py + r * 0.35f) / (r * 0.75f);
                if (dx * dx + sy * sy < 1.15f) c = Darken(c, 0.12f);
            }
            return c;
        }

        /// <summary>Расстояние до ближайшей случайной точки сетки (с переносом через край) и её случайное значение.</summary>
        private static void Cell(float u, float v, int cells, int seed, out float dist, out float rand)
        {
            float gu = u * cells, gv = v * cells;
            int cx = Mathf.FloorToInt(gu), cy = Mathf.FloorToInt(gv);
            dist = 9f;
            rand = 0f;
            for (int oy = -1; oy <= 1; oy++)
            for (int ox = -1; ox <= 1; ox++)
            {
                int ix = cx + ox, iy = cy + oy;
                int wx = ((ix % cells) + cells) % cells, wy = ((iy % cells) + cells) % cells;
                float px = ix + Hash(wx, wy, seed), py = iy + Hash(wx, wy, seed + 1);
                float d = Mathf.Sqrt((gu - px) * (gu - px) + (gv - py) * (gv - py));
                if (d < dist)
                {
                    dist = d;
                    rand = Hash(wx, wy, seed + 2);
                }
            }
        }

        /// <summary>Короткие вертикальные штрихи: −1…1 (знак — светлый/тёмный), 0 — вне штриха.</summary>
        private static float Strokes(float u, float v, int cells, int seed)
        {
            float gu = u * cells, gv = v * cells;
            int cx = Mathf.FloorToInt(gu), cy = Mathf.FloorToInt(gv);
            int wx = ((cx % cells) + cells) % cells, wy = ((cy % cells) + cells) % cells;
            if (Hash(wx, wy, seed) > 0.55f) return 0f;
            float px = cx + 0.2f + Hash(wx, wy, seed + 1) * 0.6f;
            float lean = (Hash(wx, wy, seed + 2) - 0.5f) * 0.6f;
            float fy = gv - cy;
            float dx = Mathf.Abs(gu - (px + lean * fy));
            if (dx > 0.07f || fy < 0.15f || fy > 0.85f) return 0f;
            return Hash(wx, wy, seed + 3) > 0.5f ? 1f : -1f;
        }

        // =====================================================================
        // Основа

        private delegate Color Pixel(float u, float v, int x, int y);

        private static Texture2D Generate(Pixel pixel)
        {
            var tex = new Texture2D(Size, Size, TextureFormat.RGB24, true);
            var pixels = new Color[Size * Size];
            for (int y = 0; y < Size; y++)
            for (int x = 0; x < Size; x++)
            {
                Color c = pixel(x / (float)Size, y / (float)Size, x, y);
                c.a = 1f;
                pixels[y * Size + x] = c;
            }
            tex.SetPixels(pixels);
            tex.Apply(true);
            return tex;
        }

        private static Color Lighten(Color c, float k) => Color.Lerp(c, Color.white, k);
        private static Color Darken(Color c, float k) => Color.Lerp(c, Color.black, k);

        /// <summary>Периодический фрактальный шум 0…1 (period — число ячеек на текстуру в первой октаве).</summary>
        private static float Fbm(float u, float v, int period, int octaves, int seed)
        {
            float n = 0f, amp = 0.5f, norm = 0f;
            for (int o = 0; o < octaves; o++)
            {
                int p = period << o;
                n += ValueNoise(u * p, v * p, p, seed + o * 31) * amp;
                norm += amp;
                amp *= 0.5f;
            }
            return n / norm;
        }

        private static float ValueNoise(float x, float y, int period, int seed)
        {
            int x0 = Mathf.FloorToInt(x), y0 = Mathf.FloorToInt(y);
            float fx = x - x0, fy = y - y0;
            fx = fx * fx * (3f - 2f * fx);
            fy = fy * fy * (3f - 2f * fy);
            int Wrap(int i) => ((i % period) + period) % period;
            float h00 = Hash(Wrap(x0), Wrap(y0), seed), h10 = Hash(Wrap(x0 + 1), Wrap(y0), seed);
            float h01 = Hash(Wrap(x0), Wrap(y0 + 1), seed), h11 = Hash(Wrap(x0 + 1), Wrap(y0 + 1), seed);
            return Mathf.Lerp(Mathf.Lerp(h00, h10, fx), Mathf.Lerp(h01, h11, fx), fy);
        }

        private static float Hash(int x, int y, int s)
        {
            unchecked
            {
                uint h = (uint)(x * 374761393 + y * 668265263 + s * 1442695041);
                h = (h ^ (h >> 13)) * 1274126177u;
                h ^= h >> 16;
                return (h & 0xFFFFFF) / 16777215f;
            }
        }
    }
}
