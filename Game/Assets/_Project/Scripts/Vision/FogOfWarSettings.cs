using UnityEngine;

namespace LastStand.Vision
{
    /// <summary>Настройки тумана войны (раздел MatchConfig).</summary>
    [System.Serializable]
    public sealed class FogOfWarSettings
    {
        [Tooltip("Выключено — вся карта видна, затемнения нет (отладка, сравнение).")]
        public bool enabled = true;
        [Tooltip("Клеток сетки по стороне.")]
        [Min(32)] public int resolution = 128;
        [Tooltip("Половина стороны квадрата сетки, м. Должна совпадать с областью Map_Overview.png (PlayHalf + 4 = 82).")]
        public float worldHalfSize = FogOfWar.DefaultWorldHalfSize;
        [Tooltip("Пересчётов видимости в секунду.")]
        [Min(1f)] public float updateRate = 10f;

        [Header("Вид")]
        [Tooltip("Яркость ранее разведанной, но сейчас невидимой области (0..1).")]
        [Range(0f, 1f)] public float exploredLevel = 0.5f;
        [Tooltip("Скорость смены яркости клетки, доля в секунду.")]
        [Min(0.1f)] public float fadeSpeed = 4f;
        [Tooltip("Цвет затемнения никогда не виденной области (альфа — сила затемнения).")]
        public Color unexploredColor = new Color(0.02f, 0.03f, 0.06f, 0.92f);
        [Tooltip("Цвет затемнения разведанной области (альфа — сила затемнения).")]
        public Color exploredColor = new Color(0.05f, 0.07f, 0.12f, 0.55f);
        [Tooltip("Шейдер полноэкранного затемнения (Hidden/LastStand/FogOfWar). Пусто — шейдер ищется по имени и в Resources.")]
        public Shader overlayShader;
    }
}
