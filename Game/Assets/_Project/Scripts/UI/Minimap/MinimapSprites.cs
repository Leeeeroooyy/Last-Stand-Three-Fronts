using System.Collections.Generic;
using UnityEngine;

namespace LastStand.UI.Minimap
{
    /// <summary>
    /// Простые фигуры для значков миникарты, нарисованные кодом один раз при создании миникарты
    /// (спрайты из Art/UI недоступны во время игры без ссылки из сцены). Белая заливка, при необходимости
    /// с тёмной каймой — цвет задаёт Image.color. Владелец обязан вызвать <see cref="Dispose"/>.
    /// </summary>
    internal sealed class MinimapSprites
    {
        private const int Size = 64;
        private const float Pad = 2f;          // пикс. до края текстуры
        private const float BorderWidth = 7f;  // пикс. тёмной каймы (≈ 1 пикс. на значке 10 пикс.)

        private static readonly Color BorderColor = new Color(0.04f, 0.05f, 0.08f, 1f);

        private delegate float Shape(float x, float y, float half);

        private readonly List<Object> owned = new List<Object>(16);

        /// <summary>Круг без каймы (крипы).</summary>
        public Sprite Dot { get; }
        /// <summary>Круг с тёмной каймой (заливка героя).</summary>
        public Sprite Disc { get; }
        /// <summary>Кольцо (обводка героя, пинги).</summary>
        public Sprite Ring { get; }
        /// <summary>Ромб с каймой (башни, Древний).</summary>
        public Sprite Diamond { get; }
        /// <summary>Квадрат с каймой (казармы).</summary>
        public Sprite Square { get; }
        /// <summary>Контур квадрата (лагерь нейтралов).</summary>
        public Sprite SquareOutline { get; }

        public MinimapSprites()
        {
            Dot = Make("Minimap_Dot", CircleDistance, false);
            Disc = Make("Minimap_Disc", CircleDistance, true);
            Ring = Make("Minimap_Ring", RingDistance, false);
            Diamond = Make("Minimap_Diamond", DiamondDistance, true);
            Square = Make("Minimap_Square", SquareDistance, true);
            SquareOutline = Make("Minimap_SquareOutline", SquareOutlineDistance, true);
        }

        /// <summary>Уничтожить созданные текстуры и спрайты.</summary>
        public void Dispose()
        {
            for (int i = 0; i < owned.Count; i++)
                if (owned[i] != null)
                    Object.Destroy(owned[i]);
            owned.Clear();
        }

        // Расстояния до границы фигуры в пикселях текстуры (меньше нуля — внутри).
        private static float CircleDistance(float x, float y, float half) =>
            Mathf.Sqrt(x * x + y * y) - (half - Pad);

        private static float RingDistance(float x, float y, float half)
        {
            float width = half * 0.24f;
            float mid = half - Pad - width * 0.5f;
            return Mathf.Abs(Mathf.Sqrt(x * x + y * y) - mid) - width * 0.5f;
        }

        private static float DiamondDistance(float x, float y, float half) =>
            (Mathf.Abs(x) + Mathf.Abs(y) - (half - Pad)) * 0.70710678f;

        private static float SquareDistance(float x, float y, float half) =>
            Mathf.Max(Mathf.Abs(x), Mathf.Abs(y)) - (half - Pad);

        private static float SquareOutlineDistance(float x, float y, float half)
        {
            float width = half * 0.3f;
            float mid = half - Pad - width * 0.5f;
            return Mathf.Abs(Mathf.Max(Mathf.Abs(x), Mathf.Abs(y)) - mid) - width * 0.5f;
        }

        private Sprite Make(string name, Shape shape, bool bordered)
        {
            var pixels = new Color32[Size * Size];
            float half = Size * 0.5f;
            for (int j = 0; j < Size; j++)
            {
                for (int i = 0; i < Size; i++)
                {
                    float x = i + 0.5f - half;
                    float y = j + 0.5f - half;
                    float d = shape(x, y, half);
                    float alpha = Mathf.Clamp01(0.5f - d);
                    Color c = Color.white;
                    if (bordered)
                    {
                        float inner = Mathf.Clamp01(0.5f - (d + BorderWidth));
                        c = Color.Lerp(BorderColor, Color.white, inner);
                    }
                    c.a = alpha;
                    pixels[j * Size + i] = c;
                }
            }

            var texture = new Texture2D(Size, Size, TextureFormat.RGBA32, true, false)
            {
                name = name,
                filterMode = FilterMode.Trilinear,
                wrapMode = TextureWrapMode.Clamp
            };
            texture.SetPixels32(pixels);
            texture.Apply(true, true);
            owned.Add(texture);

            Sprite sprite = Sprite.Create(texture, new Rect(0f, 0f, Size, Size), new Vector2(0.5f, 0.5f), 100f, 0,
                SpriteMeshType.FullRect);
            sprite.name = name;
            owned.Add(sprite);
            return sprite;
        }
    }
}
