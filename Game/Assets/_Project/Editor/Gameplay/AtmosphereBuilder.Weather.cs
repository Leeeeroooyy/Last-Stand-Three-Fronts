using LastStand.EditorTools.MapGeneration;
using LastStand.Map;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using U = LastStand.EditorTools.Gameplay.EditorAssetUtil;

namespace LastStand.EditorTools.Gameplay
{
    /// <summary>
    /// Визуал погоды в сцене карты: дождь и брызги вокруг точки взгляда камеры, низкий туман, объём цветокоррекции
    /// непогоды, вспышка молнии (направленный свет без теней) и шум дождя. Профили смешивает WeatherVisuals.
    /// Стоимость: до ~1500 частиц в ливень (вдвое меньше в экономном режиме), один объём пост-обработки, один свет на вспышки.
    /// </summary>
    public static partial class AtmosphereBuilder
    {
        private const string WeatherProfilePath = MapAssetFactory.DataDir + "/VP_Weather.asset";
        private const string RainSound = U.Root + "/Art/Audio/sfx_rain_loop.wav";

        private static void BuildWeather(Transform root, Transform ambient, Transform shafts, FactionAtmosphere atmo, float volumePriority)
        {
            Material rainMat = U.Particle("M_Weather_Rain", U.FxTexture("fx_rain.png"), additive: false);
            Material splashMat = U.Particle("M_Weather_Splash", U.FxTexture("fx_splash.png"), additive: false);
            Material mistMat = U.Particle("M_Weather_Mist", U.FxTexture(MistTex), additive: false);

            var weather = new GameObject("Weather").transform;
            weather.SetParent(root, false);

            ParticleSystem rain = Rain(ambient, rainMat);
            ParticleSystem splashes = Splashes(ambient, splashMat);
            ParticleSystem mist = WeatherMist(ambient, mistMat);

            var gradeGo = new GameObject("Weather Grade");
            gradeGo.transform.SetParent(weather, false);
            var grade = gradeGo.AddComponent<Volume>();
            grade.isGlobal = true;
            grade.priority = volumePriority;
            grade.weight = 0f;
            grade.sharedProfile = BuildWeatherProfile();

            var flashGo = new GameObject("Lightning Flash");
            flashGo.transform.SetParent(weather, false);
            flashGo.transform.rotation = Quaternion.Euler(68f, 25f, 0f);
            var flash = flashGo.AddComponent<Light>();
            flash.type = LightType.Directional;
            flash.color = new Color(0.78f, 0.87f, 1f);
            flash.intensity = 0f;
            flash.shadows = LightShadows.None;
            flash.enabled = false;

            var audioGo = new GameObject("Rain Audio");
            audioGo.transform.SetParent(weather, false);
            var audio = audioGo.AddComponent<AudioSource>();
            audio.clip = AssetDatabase.LoadAssetAtPath<AudioClip>(RainSound);
            audio.loop = true;
            audio.playOnAwake = false;
            audio.spatialBlend = 0f;
            audio.volume = 0f;

            var visuals = weather.gameObject.AddComponent<WeatherVisuals>();
            var so = new SerializedObject(visuals);
            so.FindProperty("atmosphere").objectReferenceValue = atmo;
            so.FindProperty("rain").objectReferenceValue = rain;
            so.FindProperty("splashes").objectReferenceValue = splashes;
            so.FindProperty("mist").objectReferenceValue = mist;
            so.FindProperty("gradeVolume").objectReferenceValue = grade;
            so.FindProperty("flashLight").objectReferenceValue = flash;
            so.FindProperty("rainAudio").objectReferenceValue = audio;
            so.FindProperty("shaftRoot").objectReferenceValue = shafts;
            WriteProfile(so.FindProperty("clear"), sun: 1f, ambientMul: 1f, fog: new Color(0f, 0f, 0f, 0f), fogDistance: 1f,
                rainRate: 0f, splashRate: 0f, mistRate: 0f, gradeWeight: 0f, rainVolume: 0f, shaftStrength: 1f, flickers: 0f);
            WriteProfile(so.FindProperty("rainy"), sun: 0.55f, ambientMul: 0.82f, fog: new Color(0.55f, 0.6f, 0.66f, 0.55f), fogDistance: 0.75f,
                rainRate: 700f, splashRate: 260f, mistRate: 0.8f, gradeWeight: 0.6f, rainVolume: 0.35f, shaftStrength: 0f, flickers: 0f);
            WriteProfile(so.FindProperty("foggy"), sun: 0.72f, ambientMul: 0.95f, fog: new Color(0.72f, 0.74f, 0.78f, 0.85f), fogDistance: 0.4f,
                rainRate: 0f, splashRate: 0f, mistRate: 3.2f, gradeWeight: 0.45f, rainVolume: 0f, shaftStrength: 0.25f, flickers: 0f);
            WriteProfile(so.FindProperty("stormy"), sun: 0.38f, ambientMul: 0.68f, fog: new Color(0.36f, 0.4f, 0.5f, 0.65f), fogDistance: 0.65f,
                rainRate: 1100f, splashRate: 380f, mistRate: 1.2f, gradeWeight: 1f, rainVolume: 0.55f, shaftStrength: 0f, flickers: 5f);
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void WriteProfile(SerializedProperty p, float sun, float ambientMul, Color fog, float fogDistance,
            float rainRate, float splashRate, float mistRate, float gradeWeight, float rainVolume, float shaftStrength, float flickers)
        {
            p.FindPropertyRelative("sun").floatValue = sun;
            p.FindPropertyRelative("ambient").floatValue = ambientMul;
            p.FindPropertyRelative("fog").colorValue = fog;
            p.FindPropertyRelative("fogDistance").floatValue = fogDistance;
            p.FindPropertyRelative("rain").floatValue = rainRate;
            p.FindPropertyRelative("splashes").floatValue = splashRate;
            p.FindPropertyRelative("mist").floatValue = mistRate;
            p.FindPropertyRelative("grade").floatValue = gradeWeight;
            p.FindPropertyRelative("rainVolume").floatValue = rainVolume;
            p.FindPropertyRelative("shafts").floatValue = shaftStrength;
            p.FindPropertyRelative("flickers").floatValue = flickers;
        }

        /// <summary>Ливень: наклонные штрихи падают из коробки над точкой взгляда (ветер с юго-запада).</summary>
        private static ParticleSystem Rain(Transform parent, Material mat)
        {
            ParticleSystem ps = NewSystem(parent, "Rain", mat, maxParticles: 1200, rate: 0f, lifetime: new Vector2(0.55f, 0.7f));
            var main = ps.main;
            main.prewarm = false;
            main.startSize = new ParticleSystem.MinMaxCurve(0.07f, 0.11f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.8f, 0.87f, 0.98f, 0.6f), new Color(0.72f, 0.8f, 0.94f, 0.42f));

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(62f, 1f, 50f);
            shape.position = new Vector3(-3f, 18f, 7f);

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(4.5f, 6f);
            vel.y = new ParticleSystem.MinMaxCurve(-33f, -29f);
            vel.z = new ParticleSystem.MinMaxCurve(1.5f, 2.5f);

            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.Stretch;
            r.velocityScale = 0.05f;
            r.lengthScale = 1.2f;
            r.maxParticleSize = 0.5f;
            return ps;
        }

        /// <summary>Брызги на земле: короткие расходящиеся кольца — то, что лучше всего видно сверху.</summary>
        private static ParticleSystem Splashes(Transform parent, Material mat)
        {
            ParticleSystem ps = NewSystem(parent, "Rain Splashes", mat, maxParticles: 500, rate: 0f, lifetime: new Vector2(0.25f, 0.4f));
            var main = ps.main;
            main.prewarm = false;
            main.startSize = new ParticleSystem.MinMaxCurve(0.6f, 1.05f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.86f, 0.93f, 1f, 0.85f), new Color(0.78f, 0.88f, 1f, 0.6f));

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(58f, 0.6f, 46f);
            shape.position = new Vector3(0f, 0.25f, 5f);

            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.2f), new Keyframe(1f, 1f)));

            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = FadeInOut(0.05f, 0.4f);

            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.HorizontalBillboard;
            r.maxParticleSize = 0.5f;
            return ps;
        }

        /// <summary>Туман и дымка непогоды: крупные плоские пятна над землёй (как дымка Сумрака, но серо-белые).</summary>
        private static ParticleSystem WeatherMist(Transform parent, Material mat)
        {
            ParticleSystem ps = NewSystem(parent, "Weather Mist", mat, maxParticles: 60, rate: 0f, lifetime: new Vector2(10f, 15f));
            var main = ps.main;
            main.prewarm = false;
            main.startSize = new ParticleSystem.MinMaxCurve(11f, 20f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.86f, 0.88f, 0.92f, 0.42f), new Color(0.74f, 0.78f, 0.84f, 0.3f));
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(76f, 2f, 60f);
            shape.position = new Vector3(0f, 1.2f, 6f);

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(0.3f, 0.8f);
            vel.y = new ParticleSystem.MinMaxCurve(0f, 0.05f);
            vel.z = new ParticleSystem.MinMaxCurve(-0.2f, 0.2f);

            var rot = ps.rotationOverLifetime;
            rot.enabled = true;
            rot.z = new ParticleSystem.MinMaxCurve(-0.05f, 0.05f);

            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = FadeInOut(0.25f, 0.7f);

            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.HorizontalBillboard;
            r.sortingFudge = 40f;
            r.maxParticleSize = 4f;
            return ps;
        }

        /// <summary>Непогода: приглушённые цвета, холоднее, чуть темнее, плотнее виньетка.</summary>
        private static VolumeProfile BuildWeatherProfile()
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(WeatherProfilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, WeatherProfilePath);
            }

            ColorAdjustments color = Get<ColorAdjustments>(profile);
            color.postExposure.Override(-0.12f);
            color.contrast.Override(6f);
            color.saturation.Override(-28f);
            color.colorFilter.Override(new Color(0.92f, 0.96f, 1f));

            WhiteBalance wb = Get<WhiteBalance>(profile);
            wb.temperature.Override(-10f);
            wb.tint.Override(0f);

            Vignette vignette = Get<Vignette>(profile);
            vignette.intensity.Override(0.32f);
            vignette.smoothness.Override(0.5f);
            vignette.color.Override(new Color(0.03f, 0.04f, 0.07f));

            Bloom bloom = Get<Bloom>(profile);
            bloom.intensity.Override(0.5f);
            bloom.tint.Override(new Color(0.85f, 0.92f, 1f));

            EditorUtility.SetDirty(profile);
            return profile;
        }
    }
}
