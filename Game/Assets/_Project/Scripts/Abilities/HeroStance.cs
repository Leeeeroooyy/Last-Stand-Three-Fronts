using System;
using UnityEngine;

namespace LastStand.Abilities
{
    /// <summary>
    /// Текущая стойка героя. Применение способности слота переключает стойку по таблице stanceBySlot
    /// (Q → A, W → B, E → C, R — без смены). Ультимейт (AnthemAbility) читает стойку каждый тик.
    /// </summary>
    [RequireComponent(typeof(HeroAbilities))]
    [DisallowMultipleComponent]
    public sealed class HeroStance : MonoBehaviour
    {
        private static readonly string[] Letters = { "A", "B", "C" };

        [Tooltip("Стойка в начале матча.")]
        [SerializeField] private Stance startStance = Stance.Defense;
        [Tooltip("Стойка, в которую переводит способность слота (Q, W, E, R): 0 — A, 1 — B, 2 — C, −1 — не меняет.")]
        [SerializeField] private int[] stanceBySlot = { 0, 1, 2, -1 };
        [Tooltip("Цвета стоек A, B, C (кольцо ультимейта, значок в HUD).")]
        [SerializeField] private Color[] colors =
        {
            new Color(1f, 0.45f, 0.25f), new Color(0.4f, 0.95f, 0.5f), new Color(0.35f, 0.8f, 1f)
        };
        [Tooltip("Названия стоек A, B, C для интерфейса.")]
        [SerializeField] private string[] names = { "ATTACK", "DEFENSE", "TEMPO" };

        private HeroAbilities abilities;

        /// <summary>Текущая стойка.</summary>
        public Stance Current { get; private set; }

        /// <summary>Стойка сменилась.</summary>
        public event Action<HeroStance> Changed;

        private void Awake()
        {
            abilities = GetComponent<HeroAbilities>();
            Current = startStance;
        }

        private void OnEnable()
        {
            if (abilities != null)
                abilities.AbilityCast += OnAbilityCast;
        }

        private void OnDisable()
        {
            if (abilities != null)
                abilities.AbilityCast -= OnAbilityCast;
        }

        private void OnAbilityCast(int slot)
        {
            if (stanceBySlot == null || slot < 0 || slot >= stanceBySlot.Length)
                return;
            int value = stanceBySlot[slot];
            if (value >= 0 && value <= (int)Stance.Tempo)
                SetStance((Stance)value);
        }

        /// <summary>Сменить стойку (вызывается применением способности).</summary>
        public void SetStance(Stance stance)
        {
            if (stance == Current)
                return;
            Current = stance;
            Changed?.Invoke(this);
        }

        /// <summary>Цвет стойки.</summary>
        public Color ColorOf(Stance stance)
        {
            int i = (int)stance;
            return colors != null && i >= 0 && i < colors.Length ? colors[i] : Color.white;
        }

        /// <summary>Название стойки (ATTACK / DEFENSE / TEMPO).</summary>
        public string NameOf(Stance stance)
        {
            int i = (int)stance;
            return names != null && i >= 0 && i < names.Length ? names[i] : string.Empty;
        }

        /// <summary>Буква стойки (A / B / C).</summary>
        public static string LetterOf(Stance stance)
        {
            int i = (int)stance;
            return i >= 0 && i < Letters.Length ? Letters[i] : string.Empty;
        }
    }
}
