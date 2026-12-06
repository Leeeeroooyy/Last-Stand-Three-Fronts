using LastStand.Core;
using UnityEngine;
using UnityEngine.Rendering;

namespace LastStand.Map
{
    /// <summary>
    /// Атмосфера двух сторон карты. По точке, на которую смотрит камера, плавно смешивает
    /// «Рассвет» (тёплое золотое солнце, пыльца в лучах) и «Сумрак» (холодный лунный свет, лиловая дымка и огоньки).
    /// Граница — река (диагональ x + z = 0).
    ///
    /// Цена в кадре — несколько присваиваний: цветокоррекция идёт в уже существующем проходе пост-обработки
    /// (вес объёма «Сумрак»), а частицы — пара лёгких систем вокруг камеры с жёстким лимитом.
    /// Экономный режим (тени «ВЫКЛ» в настройках или самый низкий уровень качества): без декоративных огней, вдвое меньше частиц.
    /// </summary>
    [DefaultExecutionOrder(1000)] // после контроллера камеры
    public sealed class FactionAtmosphere : MonoBehaviour
    {
        [System.Serializable]
        public struct Look
        {
            public Color sunColor;
            public float sunIntensity;
            public Color ambientSky;
            public Color ambientEquator;
            public Color ambientGround;
            public Color fogColor;
            public float fogStart;
            public float fogEnd;

            public static Look Lerp(in Look a, in Look b, float t) => new Look
            {
                sunColor = Color.Lerp(a.sunColor, b.sunColor, t),
                sunIntensity = Mathf.Lerp(a.sunIntensity, b.sunIntensity, t),
                ambientSky = Color.Lerp(a.ambientSky, b.ambientSky, t),
                ambientEquator = Color.Lerp(a.ambientEquator, b.ambientEquator, t),
                ambientGround = Color.Lerp(a.ambientGround, b.ambientGround, t),
                fogColor = Color.Lerp(a.fogColor, b.fogColor, t),
                fogStart = Mathf.Lerp(a.fogStart, b.fogStart, t),
                fogEnd = Mathf.Lerp(a.fogEnd, b.fogEnd, t)
            };
        }

        [SerializeField] private Camera viewCamera;
        [SerializeField] private Light sun;
        [Tooltip("Объём с цветокоррекцией «Сумрака» (приоритет выше общего). Его вес = доля Сумрака.")]
        [SerializeField] private Volume duskVolume;
        [Tooltip("Узел с частицами окружения — следует за точкой взгляда камеры.")]
        [SerializeField] private Transform ambientRoot;
        [Tooltip("Декоративные точечные огни сторон — выключаются в экономном режиме.")]
        [SerializeField] private GameObject accentLights;
        [SerializeField] private ParticleSystem[] dawnEmitters;
        [SerializeField] private ParticleSystem[] duskEmitters;
        [SerializeField] private Look dawn;
        [SerializeField] private Look dusk;
        [Tooltip("Ширина перехода через реку по оси (x + z), м.")]
        [SerializeField] private float blendWidth = 40f;
        [SerializeField] private float blendSpeed = 1.2f;
        [SerializeField] private float groundHeight = 2f;
        [Tooltip("Множитель количества частиц в экономном режиме.")]
        [SerializeField] private float lowQualityParticles = 0.5f;

        private float blend = -1f;
        private float appliedBlend = -1f;
        private float[] dawnRates;
        private float[] duskRates;
        private int qualityLevel = -1;
        private bool settingsDirty = true;
        private float qualityScale = 1f;

        // Погода (WeatherVisuals): множители солнца и окружения, цвет и густота дымки.
        private float weatherSun = 1f, weatherAmbient = 1f, weatherFogDistance = 1f;
        private Color weatherFog = new Color(0f, 0f, 0f, 0f);
        private float weatherParticles = 1f;
        private bool weatherDirty;

        /// <summary>Доля «Сумрака» в точке взгляда: 0 — Рассвет, 1 — Сумрак.</summary>
        public float DuskBlend => Mathf.Max(0f, blend);

        /// <summary>Наложить погоду поверх вида стороны (вызывает WeatherVisuals каждый кадр; применяется при изменении).</summary>
        public void SetWeather(float sunMultiplier, float ambientMultiplier, Color fogColor, float fogDistanceMultiplier,
            float ambientParticles = 1f)
        {
            if (Mathf.Abs(sunMultiplier - weatherSun) < 0.002f && Mathf.Abs(ambientMultiplier - weatherAmbient) < 0.002f &&
                Mathf.Abs(ambientParticles - weatherParticles) < 0.01f &&
                Mathf.Abs(fogDistanceMultiplier - weatherFogDistance) < 0.002f &&
                Mathf.Abs(fogColor.r - weatherFog.r) + Mathf.Abs(fogColor.g - weatherFog.g) +
                Mathf.Abs(fogColor.b - weatherFog.b) + Mathf.Abs(fogColor.a - weatherFog.a) < 0.004f)
                return;
            weatherSun = sunMultiplier;
            weatherAmbient = ambientMultiplier;
            weatherFog = fogColor;
            weatherFogDistance = Mathf.Max(0.05f, fogDistanceMultiplier);
            weatherParticles = Mathf.Clamp01(ambientParticles);
            weatherDirty = true;
        }

        /// <summary>Доля «Сумрака» в произвольной точке карты (та же кривая, что и для камеры).</summary>
        public float DuskAt(Vector3 world)
        {
            float half = Mathf.Max(1f, blendWidth * 0.5f);
            float x = Mathf.Clamp01(((world.x + world.z) + half) / (2f * half));
            return x * x * (3f - 2f * x);
        }

        private void Awake()
        {
            if (viewCamera == null) viewCamera = Camera.main;
            dawnRates = CaptureRates(dawnEmitters);
            duskRates = CaptureRates(duskEmitters);
        }

        private void OnEnable()
        {
            blend = -1f;
            appliedBlend = -1f;
            settingsDirty = true;
            GameSettings.Changed += MarkSettingsDirty;
        }

        private void OnDisable() => GameSettings.Changed -= MarkSettingsDirty;

        private void MarkSettingsDirty() => settingsDirty = true;

        /// <summary>Экономный режим: игрок выключил тени или выбран самый низкий из нескольких уровней качества.</summary>
        private static bool LowEnd(int quality) =>
            GameSettings.Shadows == 0 || (quality == 0 && QualitySettings.names.Length > 1);

        private void LateUpdate()
        {
            if (viewCamera == null)
            {
                viewCamera = Camera.main;
                if (viewCamera == null) return;
            }

            Vector3 focus = Focus(viewCamera.transform);
            if (ambientRoot != null)
                ambientRoot.position = focus;

            float target = DuskAt(focus);
            blend = blend < 0f ? target : Mathf.MoveTowards(blend, target, blendSpeed * Time.unscaledDeltaTime);

            int q = QualitySettings.GetQualityLevel();
            bool qualityChanged = q != qualityLevel || settingsDirty;
            if (qualityChanged)
            {
                qualityLevel = q;
                settingsDirty = false;
                bool low = LowEnd(q);
                qualityScale = low ? lowQualityParticles : 1f;
                if (accentLights != null)
                    accentLights.SetActive(!low);
            }

            if (!qualityChanged && !weatherDirty && Mathf.Abs(blend - appliedBlend) < 0.002f)
                return;
            appliedBlend = blend;
            weatherDirty = false;
            Apply(blend);
        }

        private Vector3 Focus(Transform cam)
        {
            Vector3 dir = cam.forward;
            if (dir.y > -0.05f)
                return new Vector3(cam.position.x, groundHeight, cam.position.z);
            float d = (groundHeight - cam.position.y) / dir.y;
            Vector3 p = cam.position + dir * d;
            p.y = groundHeight;
            return p;
        }

        private void Apply(float t)
        {
            Look look = Look.Lerp(dawn, dusk, t);

            if (sun != null)
            {
                sun.color = look.sunColor;
                sun.intensity = look.sunIntensity * weatherSun;
            }

            RenderSettings.ambientSkyColor = look.ambientSky * weatherAmbient;
            RenderSettings.ambientEquatorColor = look.ambientEquator * weatherAmbient;
            RenderSettings.ambientGroundColor = look.ambientGround * weatherAmbient;
            Color weatherFogRgb = new Color(weatherFog.r, weatherFog.g, weatherFog.b, 1f);
            RenderSettings.fogColor = Color.Lerp(look.fogColor, weatherFogRgb, Mathf.Clamp01(weatherFog.a));
            RenderSettings.fogStartDistance = look.fogStart * weatherFogDistance;
            RenderSettings.fogEndDistance = look.fogEnd * Mathf.Lerp(1f, weatherFogDistance, 0.85f);

            if (duskVolume != null)
                duskVolume.weight = t;

            // Частицы стороны появляются только на её половине; уже выпущенные доживают свой срок.
            // В непогоду пыльца и огоньки стихают (их заменяют дождь и туман).
            SetRates(dawnEmitters, dawnRates, Mathf.Clamp01(1f - t * 1.25f) * qualityScale * weatherParticles);
            SetRates(duskEmitters, duskRates, Mathf.Clamp01(t * 1.25f - 0.25f) * qualityScale * weatherParticles);
        }

        private static float[] CaptureRates(ParticleSystem[] systems)
        {
            if (systems == null) return System.Array.Empty<float>();
            var rates = new float[systems.Length];
            for (int i = 0; i < systems.Length; i++)
                rates[i] = systems[i] != null ? systems[i].emission.rateOverTimeMultiplier : 0f;
            return rates;
        }

        private static void SetRates(ParticleSystem[] systems, float[] rates, float k)
        {
            if (systems == null) return;
            for (int i = 0; i < systems.Length && i < rates.Length; i++)
            {
                if (systems[i] == null) continue;
                var emission = systems[i].emission;
                emission.rateOverTimeMultiplier = rates[i] * k;
            }
        }
    }
}
