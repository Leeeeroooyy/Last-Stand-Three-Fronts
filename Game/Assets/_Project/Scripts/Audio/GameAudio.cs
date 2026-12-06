using System.Collections.Generic;
using LastStand.Core;
using LastStand.Match;
using UnityEngine;

namespace LastStand.Audio
{
    /// <summary>
    /// Звуки матча. Громкость и панорама считаются по положению на экране (камера высоко, поэтому
    /// обычное 3D-затухание по расстоянию до камеры не подходит), звуки за кадром не играют.
    /// Пул источников и ограничение частоты не дают толпе крипов превратиться в шум.
    /// </summary>
    public static class GameAudio
    {
        private const int Voices = 20;
        private const float MinInterval = 0.06f;

        private static readonly List<AudioSource> pool = new List<AudioSource>(Voices);
        private static readonly Dictionary<AudioClip[], float> lastPlayed = new Dictionary<AudioClip[], float>();
        private static Transform root;
        private static int next;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            pool.Clear();
            lastPlayed.Clear();
            root = null;
            next = 0;
        }

        private static AudioLibrary Library
        {
            get
            {
                MatchManager match = MatchManager.Instance;
                return match != null && match.Config != null ? match.Config.audio : null;
            }
        }

        // ---------- События игры ----------

        public static void PlayHit(Unit target, bool ranged)
        {
            AudioLibrary lib = Library;
            if (lib == null || target == null) return;
            AudioClip[] set = target.IsStructure ? lib.structureHit : ranged ? lib.projectileHit : lib.meleeHit;
            Play(set, target.HitPosition, target.IsHero ? 0.9f : 0.6f);
        }

        public static void PlayDeath(Unit unit)
        {
            AudioLibrary lib = Library;
            if (lib != null && unit != null) Play(lib.unitDeath, unit.Position, unit.IsHero ? 1f : 0.7f);
        }

        public static void PlayStructureDestroyed(Vector3 position)
        {
            AudioLibrary lib = Library;
            if (lib != null) Play(lib.structureDestroyed, position, 1f, ignoreThrottle: true);
        }

        public static void PlayCast(Vector3 position)
        {
            AudioLibrary lib = Library;
            if (lib != null) Play(lib.abilityCast, position, 0.9f, ignoreThrottle: true);
        }

        public static void PlayFootstep(Vector3 position)
        {
            AudioLibrary lib = Library;
            if (lib != null) Play(lib.footstep, position, 0.25f);
        }

        /// <summary>Звон монет за добивание — только у игрока, получившего золото (2D).</summary>
        public static void PlayGold()
        {
            AudioLibrary lib = Library;
            if (lib != null) Play2D(lib.goldGain, 0.55f);
        }

        public static void PlayUi(bool error)
        {
            AudioLibrary lib = Library;
            if (lib != null) Play2D(error ? lib.uiError : lib.uiClick, error ? 0.7f : 0.5f);
        }

        // ---------- Воспроизведение ----------

        public static void Play(AudioClip[] clips, Vector3 position, float volume = 1f, bool ignoreThrottle = false)
        {
            Camera cam = Camera.main;
            if (cam == null)
                return;
            Vector3 vp = cam.WorldToViewportPoint(position);
            if (vp.z <= 0f || vp.x < -0.15f || vp.x > 1.15f || vp.y < -0.15f || vp.y > 1.15f)
                return;

            // Тише к краям экрана, панорама — по горизонтали.
            float off = Mathf.Max(Mathf.Abs(vp.x - 0.5f), Mathf.Abs(vp.y - 0.5f));
            float edge = 1f - 0.55f * Mathf.Clamp01((off - 0.25f) / 0.4f);
            PlayInternal(clips, volume * edge * GameSettings.EffectsVolume, Mathf.Clamp((vp.x - 0.5f) * 1.1f, -0.8f, 0.8f), ignoreThrottle);
        }

        /// <summary>Звук мира без позиции (гром): громкость «Эффекты» в настройках.</summary>
        public static void PlayEffect2D(AudioClip[] clips, float volume = 1f) =>
            PlayInternal(clips, volume * GameSettings.EffectsVolume, 0f, true);

        /// <summary>Звук интерфейса (без позиции, громкость — «Интерфейс» в настройках).</summary>
        public static void Play2D(AudioClip[] clips, float volume = 1f) =>
            PlayInternal(clips, volume * GameSettings.InterfaceVolume, 0f, true);

        private static void PlayInternal(AudioClip[] clips, float volume, float pan, bool ignoreThrottle)
        {
            if (clips == null || clips.Length == 0)
                return;
            float now = Time.unscaledTime;
            if (!ignoreThrottle && lastPlayed.TryGetValue(clips, out float last) && now - last < MinInterval)
                return;
            lastPlayed[clips] = now;

            AudioClip clip = clips[Random.Range(0, clips.Length)];
            if (clip == null)
                return;
            AudioSource source = NextSource();
            source.clip = clip;
            source.volume = volume * (Library != null ? Library.masterVolume : 1f);
            source.panStereo = pan;
            source.pitch = Random.Range(0.93f, 1.07f);
            source.Play();
        }

        private static AudioSource NextSource()
        {
            if (root == null)
            {
                pool.Clear();
                root = new GameObject("[GameAudio]").transform;
                for (int i = 0; i < Voices; i++)
                {
                    var s = new GameObject("Voice").AddComponent<AudioSource>();
                    s.transform.SetParent(root, false);
                    s.playOnAwake = false;
                    s.spatialBlend = 0f;
                    pool.Add(s);
                }
            }

            // Свободный голос, иначе — по кругу (самый старый).
            for (int i = 0; i < pool.Count; i++)
            {
                int k = (next + i) % pool.Count;
                if (!pool[k].isPlaying)
                {
                    next = (k + 1) % pool.Count;
                    return pool[k];
                }
            }
            AudioSource oldest = pool[next];
            next = (next + 1) % pool.Count;
            return oldest;
        }
    }
}
