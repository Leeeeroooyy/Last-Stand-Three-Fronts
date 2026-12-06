using UnityEngine;

namespace LastStand.Core
{
    /// <summary>
    /// Случайность, влияющая на игру (урон атаки, награда за крипа, погода, молнии, разлёт лягушек).
    /// Всё такое должно решаться в одном месте — на стороне, которая ведёт матч (в сети — на сервере),
    /// и с известным зерном, чтобы матч можно было воспроизвести. Чисто визуальная случайность
    /// (тряска, искры, звуки) по-прежнему берёт UnityEngine.Random.
    /// </summary>
    public static class MatchRandom
    {
        private static System.Random rng = new System.Random(1);

        /// <summary>Зерно текущего матча.</summary>
        public static int Seed { get; private set; } = 1;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Reset(1);

        /// <summary>Новый матч — новое зерно (MatchManager при старте).</summary>
        public static void Reset(int seed)
        {
            Seed = seed;
            rng = new System.Random(seed);
        }

        /// <summary>[0, 1).</summary>
        public static float Value => (float)rng.NextDouble();

        /// <summary>[min, max] для float.</summary>
        public static float Range(float min, float max) => min + (max - min) * Value;

        /// <summary>[min, max) для int, как UnityEngine.Random.Range.</summary>
        public static int Range(int min, int max) => max <= min ? min : rng.Next(min, max);

        public static Vector2 InsideUnitCircle()
        {
            float a = Value * Mathf.PI * 2f;
            float r = Mathf.Sqrt(Value);
            return new Vector2(Mathf.Cos(a) * r, Mathf.Sin(a) * r);
        }
    }
}
