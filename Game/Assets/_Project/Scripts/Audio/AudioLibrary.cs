using UnityEngine;

namespace LastStand.Audio
{
    /// <summary>Наборы звуков матча. Из набора каждый раз берётся случайный клип, чтобы удары не звучали одинаково.</summary>
    [CreateAssetMenu(menuName = "Last Stand/Audio Library", fileName = "AudioLibrary")]
    public sealed class AudioLibrary : ScriptableObject
    {
        [Range(0f, 1f)] public float masterVolume = 0.8f;

        [Header("Бой")]
        public AudioClip[] meleeHit;
        public AudioClip[] projectileHit;
        public AudioClip[] structureHit;
        public AudioClip[] unitDeath;
        public AudioClip[] structureDestroyed;

        [Header("Герой")]
        public AudioClip[] abilityCast;
        public AudioClip[] footstep;

        [Header("Интерфейс")]
        public AudioClip[] uiClick;
        [Tooltip("Золото за добивание (слышит только тот, кто получил).")]
        public AudioClip[] goldGain;
        public AudioClip[] uiError;
    }
}
