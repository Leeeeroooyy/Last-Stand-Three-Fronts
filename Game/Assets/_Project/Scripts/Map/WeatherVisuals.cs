using LastStand.Core;
using LastStand.Match;
using UnityEngine;
using UnityEngine.Rendering;

namespace LastStand.Map
{
    /// <summary>
    /// Визуал и звук погоды. Плавно смешивает профили «ясно / дождь / туман / гроза»: дождь и брызги вокруг точки
    /// взгляда камеры, низкий туман, приглушённое солнце и густая дымка (через FactionAtmosphere), цветокоррекция,
    /// шум дождя и вспышки молний. Игровые эффекты погоды — в WeatherSystem / WeatherEffects.
    /// </summary>
    [DefaultExecutionOrder(900)] // до FactionAtmosphere (1000): она применяет переданные здесь значения в том же кадре
    public sealed class WeatherVisuals : MonoBehaviour
    {
        [System.Serializable]
        public struct Profile
        {
            [Tooltip("Множитель силы солнца.")] public float sun;
            [Tooltip("Множитель окружающего света.")] public float ambient;
            [Tooltip("Цвет дымки; альфа — насколько он заменяет цвет стороны.")] public Color fog;
            [Tooltip("Множитель дальности дымки (меньше — гуще).")] public float fogDistance;
            public float rain;
            public float splashes;
            public float mist;
            [Tooltip("Вес объёма цветокоррекции непогоды.")] public float grade;
            [Tooltip("Громкость шума дождя.")] public float rainVolume;
            [Tooltip("Солнечные лучи, пыльца и огоньки сторон (0 — нет, 1 — как в ясную погоду).")] public float shafts;
            [Tooltip("Зарницы в небе: вспышек в минуту.")] public float flickers;

            public static Profile Lerp(in Profile a, in Profile b, float t) => new Profile
            {
                sun = Mathf.Lerp(a.sun, b.sun, t),
                ambient = Mathf.Lerp(a.ambient, b.ambient, t),
                fog = Color.Lerp(a.fog, b.fog, t),
                fogDistance = Mathf.Lerp(a.fogDistance, b.fogDistance, t),
                rain = Mathf.Lerp(a.rain, b.rain, t),
                splashes = Mathf.Lerp(a.splashes, b.splashes, t),
                mist = Mathf.Lerp(a.mist, b.mist, t),
                grade = Mathf.Lerp(a.grade, b.grade, t),
                rainVolume = Mathf.Lerp(a.rainVolume, b.rainVolume, t),
                shafts = Mathf.Lerp(a.shafts, b.shafts, t),
                flickers = Mathf.Lerp(a.flickers, b.flickers, t)
            };
        }

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        [SerializeField] private FactionAtmosphere atmosphere;
        [SerializeField] private ParticleSystem rain;
        [SerializeField] private ParticleSystem splashes;
        [SerializeField] private ParticleSystem mist;
        [SerializeField] private Volume gradeVolume;
        [SerializeField] private Light flashLight;
        [SerializeField] private AudioSource rainAudio;
        [SerializeField] private Transform shaftRoot;
        [SerializeField] private Color shaftColor = new Color(1f, 0.84f, 0.56f, 0.26f);
        [SerializeField] private float flashIntensity = 2.6f;
        [SerializeField] private Profile clear;
        [SerializeField] private Profile rainy;
        [SerializeField] private Profile foggy;
        [SerializeField] private Profile stormy;

        private readonly float[] weights = { 1f, 0f, 0f, 0f };
        private Renderer[] shaftRenderers;
        private MaterialPropertyBlock block;
        private float appliedShafts = -1f;
        private float flash;
        private float nextFlicker;
        private float qualityScale = 1f;
        private bool settingsDirty = true;

        /// <summary>Текущий смешанный профиль (для тестов и отладки).</summary>
        public Profile Current { get; private set; }

        private void Awake()
        {
            if (shaftRoot != null)
                shaftRenderers = shaftRoot.GetComponentsInChildren<Renderer>(true);
            Current = clear;
            SetRate(rain, 0f);
            SetRate(splashes, 0f);
            SetRate(mist, 0f);
        }

        private void OnEnable()
        {
            WeatherSystem.LightningStruck += OnLightning;
            GameSettings.Changed += MarkSettingsDirty;
            settingsDirty = true;
        }

        private void OnDisable()
        {
            WeatherSystem.LightningStruck -= OnLightning;
            GameSettings.Changed -= MarkSettingsDirty;
        }

        private void MarkSettingsDirty() => settingsDirty = true;

        private void OnLightning(Vector3 point) => flash = 1f;

        private void Update()
        {
            if (settingsDirty)
            {
                settingsDirty = false;
                qualityScale = GameSettings.Shadows == 0 ? 0.5f : 1f;
            }

            WeatherSystem system = WeatherSystem.Instance;
            WeatherKind kind = system != null ? system.Current : WeatherKind.Clear;
            float transition = system != null ? Mathf.Max(0.1f, system.TransitionTime) : 6f;
            float step = Time.deltaTime / transition;
            for (int i = 0; i < weights.Length; i++)
                weights[i] = Mathf.MoveTowards(weights[i], i == (int)kind ? 1f : 0f, step);

            Profile p = Blend();
            Current = p;

            if (atmosphere != null)
                atmosphere.SetWeather(p.sun, p.ambient, p.fog, p.fogDistance, p.shafts);
            if (gradeVolume != null)
                gradeVolume.weight = p.grade;

            SetRate(rain, p.rain * qualityScale);
            SetRate(splashes, p.splashes * qualityScale);
            SetRate(mist, p.mist * qualityScale);

            if (rainAudio != null)
            {
                float volume = p.rainVolume * GameSettings.EffectsVolume;
                rainAudio.volume = volume;
                if (volume > 0.001f && !rainAudio.isPlaying) rainAudio.Play();
                else if (volume <= 0.001f && rainAudio.isPlaying) rainAudio.Stop();
            }

            UpdateShafts(p.shafts);
            UpdateFlash(p.flickers);
        }

        private Profile Blend()
        {
            float total = weights[0] + weights[1] + weights[2] + weights[3];
            if (total <= 0.0001f) return clear;
            Profile p = clear;
            float acc = weights[0] / total;
            p = Profile.Lerp(p, rainy, Mix(ref acc, weights[1] / total));
            p = Profile.Lerp(p, foggy, Mix(ref acc, weights[2] / total));
            p = Profile.Lerp(p, stormy, Mix(ref acc, weights[3] / total));
            return p;
        }

        /// <summary>Доля нового профиля при последовательном смешивании (сумма весов остаётся 1).</summary>
        private static float Mix(ref float acc, float w)
        {
            acc += w;
            return acc > 0.0001f ? w / acc : 0f;
        }

        private void UpdateShafts(float strength)
        {
            if (shaftRenderers == null || Mathf.Abs(strength - appliedShafts) < 0.01f)
                return;
            appliedShafts = strength;
            block ??= new MaterialPropertyBlock();
            Color c = shaftColor;
            c.a *= Mathf.Clamp01(strength);
            block.SetColor(BaseColorId, c);
            foreach (Renderer r in shaftRenderers)
            {
                if (r == null) continue;
                r.enabled = strength > 0.02f;
                r.SetPropertyBlock(block);
            }
        }

        private void UpdateFlash(float flickersPerMinute)
        {
            // Зарницы: короткие вспышки неба в грозу (без урона и звука).
            if (flickersPerMinute > 0.1f && Time.time >= nextFlicker)
            {
                if (nextFlicker > 0f) flash = Mathf.Max(flash, Random.Range(0.25f, 0.55f));
                nextFlicker = Time.time + 60f / flickersPerMinute * Random.Range(0.5f, 1.5f);
            }
            flash = Mathf.MoveTowards(flash, 0f, Time.deltaTime * 3.2f);
            if (flashLight == null)
                return;
            // Двойная вспышка: короткий провал посередине, как у настоящей молнии.
            float shaped = flash * (flash > 0.55f && flash < 0.7f ? 0.35f : 1f);
            flashLight.intensity = shaped * flashIntensity;
            flashLight.enabled = shaped > 0.01f;
        }

        private static void SetRate(ParticleSystem ps, float rate)
        {
            if (ps == null) return;
            var e = ps.emission;
            e.rateOverTimeMultiplier = rate;
        }
    }
}
