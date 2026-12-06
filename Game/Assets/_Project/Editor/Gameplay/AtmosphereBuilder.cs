using System.Collections.Generic;
using System.IO;
using LastStand.EditorTools.MapGeneration;
using LastStand.Map;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;
using U = LastStand.EditorTools.Gameplay.EditorAssetUtil;

namespace LastStand.EditorTools.Gameplay
{
    /// <summary>
    /// Атмосфера сторон: «Рассвет» — тёплое низкое солнце, золотая пыльца и лучи света;
    /// «Сумрак» — холодный лунный свет, лиловая дымка над землёй и блуждающие огоньки.
    ///
    /// Всё дешёвое: без новых проходов рендера и без теней от дополнительных источников.
    /// Цветокоррекция стороны — второй объём в том же проходе пост-обработки (вес меняет FactionAtmosphere),
    /// частицы — три системы вокруг камеры (≤ 320 частиц), лучи — статичные аддитивные полосы,
    /// огни построек — точечные источники без теней (Forward+ считает их по кластерам).
    ///
    /// Меню: Last Stand ▸ Art ▸ Apply Atmosphere. Также вызывается из Build All / Setup Scene Only и генератора карты.
    /// Идемпотентно: пересоздаёт только узел «--- Atmosphere ---».
    /// </summary>
    public static partial class AtmosphereBuilder
    {
        private const string RootName = "--- Atmosphere ---";
        private const string LightName = "Glow Light";
        private const string DuskProfilePath = MapAssetFactory.DataDir + "/VP_Dusk.asset";
        private const string GlobalProfilePath = MapAssetFactory.DataDir + "/VP_ThreeFronts.asset";
        private const string ShaftTex = "fx_shaft.png";
        private const string MistTex = "fx_mist.png";

        // Направление солнца: свет приходит из угла Рассвета (юго-запад) и падает на северо-восток.
        private static readonly Quaternion SunRotation = Quaternion.Euler(42f, 58f, 0f);

        private static readonly Color DawnLight = new Color(1f, 0.8f, 0.5f);
        private static readonly Color DuskLight = new Color(0.66f, 0.42f, 1f);

        public static FactionAtmosphere.Look DawnLook => new FactionAtmosphere.Look
        {
            sunColor = new Color(1f, 0.89f, 0.72f),
            sunIntensity = 1.3f,
            ambientSky = new Color(0.56f, 0.56f, 0.62f),
            ambientEquator = new Color(0.46f, 0.41f, 0.36f),
            ambientGround = new Color(0.24f, 0.19f, 0.15f),
            fogColor = new Color(0.82f, 0.74f, 0.6f),
            fogStart = 55f,
            fogEnd = 190f
        };

        public static FactionAtmosphere.Look DuskLook => new FactionAtmosphere.Look
        {
            sunColor = new Color(0.84f, 0.82f, 1f),
            sunIntensity = 1.1f,
            ambientSky = new Color(0.48f, 0.46f, 0.62f),
            ambientEquator = new Color(0.38f, 0.34f, 0.45f),
            ambientGround = new Color(0.18f, 0.15f, 0.21f),
            fogColor = new Color(0.38f, 0.32f, 0.52f),
            fogStart = 45f,
            fogEnd = 165f
        };

        [MenuItem("Last Stand/Art/Apply Atmosphere (Dawn & Dusk lighting)", priority = 32)]
        public static void ApplyMenu()
        {
            if (!EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            if (EditorSceneManager.GetActiveScene().path != ThreeFrontsMapGenerator.ScenePath)
            {
                if (AssetDatabase.LoadAssetAtPath<SceneAsset>(ThreeFrontsMapGenerator.ScenePath) == null)
                {
                    Debug.LogError("[Last Stand] Нет сцены карты — сначала Last Stand ▸ Map ▸ Generate Three Fronts Map.");
                    return;
                }
                EditorSceneManager.OpenScene(ThreeFrontsMapGenerator.ScenePath, OpenSceneMode.Single);
            }
            Apply();
            EditorSceneManager.SaveScene(EditorSceneManager.GetActiveScene());
        }

        /// <summary>Ставит атмосферу в активную сцену карты (сцену не сохраняет).</summary>
        public static void Apply()
        {
            var scene = EditorSceneManager.GetActiveScene();
            foreach (GameObject r in scene.GetRootGameObjects())
                if (r.name == RootName)
                    Object.DestroyImmediate(r);

            EnsureTextures();
            Material motes = U.Particle("M_Atmo_Motes", U.FxTexture("fx_soft.png"));
            Material mist = U.Particle("M_Atmo_Mist", U.FxTexture(MistTex), additive: false);
            Material shaft = U.Particle("M_Atmo_Shaft", U.FxTexture(ShaftTex));
            shaft.SetColor("_BaseColor", new Color(1f, 0.84f, 0.56f, 0.26f));
            EditorUtility.SetDirty(shaft);

            Volume globalVolume = TuneGlobalProfile();
            VolumeProfile duskProfile = BuildDuskProfile();

            Light sun = SetupSun();

            var root = new GameObject(RootName).transform;

            var duskGo = new GameObject("Dusk Grade");
            duskGo.transform.SetParent(root, false);
            var duskVolume = duskGo.AddComponent<Volume>();
            duskVolume.isGlobal = true;
            duskVolume.priority = (globalVolume != null ? globalVolume.priority : 0f) + 10f;
            duskVolume.weight = 0f;
            duskVolume.sharedProfile = duskProfile;

            Transform ambient = Child(root, "Ambient Particles");
            ParticleSystem sunMotes = SunMotes(ambient, motes);
            ParticleSystem wisps = DuskWisps(ambient, motes);
            ParticleSystem duskMist = DuskMist(ambient, mist);

            Transform shafts = Child(root, "Sun Shafts");
            BuildSunShafts(shafts, shaft);
            Transform accents = Child(root, "Faction Lights");
            BuildFactionLights(accents);
            EnsureStructureLights();

            var atmo = root.gameObject.AddComponent<FactionAtmosphere>();
            var so = new SerializedObject(atmo);
            Camera cam = Camera.main != null ? Camera.main : Object.FindAnyObjectByType<Camera>();
            so.FindProperty("viewCamera").objectReferenceValue = cam;
            so.FindProperty("sun").objectReferenceValue = sun;
            so.FindProperty("duskVolume").objectReferenceValue = duskVolume;
            so.FindProperty("ambientRoot").objectReferenceValue = ambient;
            so.FindProperty("accentLights").objectReferenceValue = accents.gameObject;
            SetArray(so.FindProperty("dawnEmitters"), sunMotes);
            SetArray(so.FindProperty("duskEmitters"), wisps, duskMist);
            WriteLook(so.FindProperty("dawn"), DawnLook);
            WriteLook(so.FindProperty("dusk"), DuskLook);
            so.ApplyModifiedPropertiesWithoutUndo();

            BuildWeather(root, ambient, shafts, atmo, duskVolume.priority + 10f);

            // В редакторе сцена выглядит как сторона Рассвета (стартовая база игрока).
            FactionAtmosphere.Look look = DawnLook;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = look.ambientSky;
            RenderSettings.ambientEquatorColor = look.ambientEquator;
            RenderSettings.ambientGroundColor = look.ambientGround;
            RenderSettings.fog = true;
            RenderSettings.fogMode = FogMode.Linear;
            RenderSettings.fogColor = look.fogColor;
            RenderSettings.fogStartDistance = look.fogStart;
            RenderSettings.fogEndDistance = look.fogEnd;
            if (sun != null)
            {
                sun.color = look.sunColor;
                sun.intensity = look.sunIntensity;
                RenderSettings.sun = sun;
            }

            EditorSceneManager.MarkSceneDirty(scene);
            AssetDatabase.SaveAssets();
            Debug.Log("[Last Stand] Атмосфера Рассвета и Сумрака применена.");
        }

        // ================= Солнце и пост-обработка =================

        private static Light SetupSun()
        {
            Light sun = RenderSettings.sun;
            if (sun == null)
            {
                foreach (Light l in Object.FindObjectsByType<Light>(FindObjectsInactive.Include))
                    if (l.type == LightType.Directional) { sun = l; break; }
            }
            if (sun == null)
                return null;

            sun.transform.rotation = SunRotation;
            sun.shadows = LightShadows.Soft;
            sun.shadowStrength = 0.72f;
            sun.shadowBias = 0.05f;
            sun.shadowNormalBias = 0.4f;
            EditorUtility.SetDirty(sun);
            return sun;
        }

        /// <summary>Общий профиль — «Рассвет»: тёплые света, чуть прохладные тени, мягкое свечение кристаллов.</summary>
        private static Volume TuneGlobalProfile()
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(GlobalProfilePath);
            if (profile == null)
                return null;

            Bloom bloom = Get<Bloom>(profile);
            bloom.threshold.Override(0.95f);
            bloom.intensity.Override(0.6f);
            bloom.scatter.Override(0.7f);
            bloom.tint.Override(new Color(1f, 0.92f, 0.82f));

            ColorAdjustments color = Get<ColorAdjustments>(profile);
            color.postExposure.Override(0.05f);
            color.contrast.Override(12f);
            color.saturation.Override(4f);
            color.colorFilter.Override(Color.white);

            WhiteBalance wb = Get<WhiteBalance>(profile);
            wb.temperature.Override(8f);
            wb.tint.Override(0f);

            SplitToning split = Get<SplitToning>(profile);
            split.shadows.Override(new Color(0.47f, 0.46f, 0.56f));
            split.highlights.Override(new Color(0.6f, 0.53f, 0.43f));
            split.balance.Override(10f);

            Vignette vignette = Get<Vignette>(profile);
            vignette.intensity.Override(0.22f);
            vignette.smoothness.Override(0.45f);
            vignette.color.Override(new Color(0.08f, 0.04f, 0.02f));

            EditorUtility.SetDirty(profile);

            foreach (Volume v in Object.FindObjectsByType<Volume>(FindObjectsInactive.Include))
                if (v.isGlobal && v.sharedProfile == profile)
                    return v;
            return null;
        }

        /// <summary>«Сумрак»: лунный холод, лиловые тени, приглушённая насыщенность, ярче свечение кристаллов.</summary>
        private static VolumeProfile BuildDuskProfile()
        {
            var profile = AssetDatabase.LoadAssetAtPath<VolumeProfile>(DuskProfilePath);
            if (profile == null)
            {
                profile = ScriptableObject.CreateInstance<VolumeProfile>();
                AssetDatabase.CreateAsset(profile, DuskProfilePath);
            }

            Bloom bloom = Get<Bloom>(profile);
            bloom.intensity.Override(0.8f);
            bloom.tint.Override(new Color(0.88f, 0.8f, 1f));

            ColorAdjustments color = Get<ColorAdjustments>(profile);
            color.postExposure.Override(-0.1f);
            color.contrast.Override(14f);
            color.saturation.Override(0f);
            color.colorFilter.Override(new Color(0.95f, 0.93f, 1f));

            WhiteBalance wb = Get<WhiteBalance>(profile);
            wb.temperature.Override(-7f);
            wb.tint.Override(5f);

            SplitToning split = Get<SplitToning>(profile);
            split.shadows.Override(new Color(0.47f, 0.43f, 0.58f));
            split.highlights.Override(new Color(0.52f, 0.5f, 0.55f));
            split.balance.Override(-20f);

            Vignette vignette = Get<Vignette>(profile);
            vignette.intensity.Override(0.28f);
            vignette.color.Override(new Color(0.06f, 0.02f, 0.12f));

            EditorUtility.SetDirty(profile);
            return profile;
        }

        private static T Get<T>(VolumeProfile profile) where T : VolumeComponent
        {
            if (profile.TryGet(out T existing))
                return existing;
            T c = profile.Add<T>(false);
            c.name = typeof(T).Name;
            c.hideFlags = HideFlags.HideInInspector | HideFlags.HideInHierarchy;
            AssetDatabase.AddObjectToAsset(c, profile);
            return c;
        }

        // ================= Частицы вокруг камеры =================

        private static ParticleSystem SunMotes(Transform parent, Material mat) =>
            Ambient(parent, "Sun Motes", mat, maxParticles: 150, rate: 16f, lifetime: new Vector2(6f, 10f),
                size: new Vector2(0.3f, 0.65f), colorA: new Color(1f, 0.82f, 0.42f, 0.9f), colorB: new Color(1f, 0.95f, 0.72f, 0.7f),
                boxSize: new Vector3(66f, 7f, 52f), boxOffset: new Vector3(0f, 3.8f, 5f),
                velMin: new Vector3(-0.18f, 0.04f, -0.12f), velMax: new Vector3(0.18f, 0.22f, 0.12f), twinkle: false);

        private static ParticleSystem DuskWisps(Transform parent, Material mat) =>
            Ambient(parent, "Dusk Wisps", mat, maxParticles: 140, rate: 15f, lifetime: new Vector2(5f, 9f),
                size: new Vector2(0.35f, 0.8f), colorA: new Color(0.82f, 0.52f, 1f, 1f), colorB: new Color(0.5f, 0.8f, 1f, 0.9f),
                boxSize: new Vector3(66f, 5f, 52f), boxOffset: new Vector3(0f, 2.6f, 5f),
                velMin: new Vector3(-0.25f, 0.1f, -0.25f), velMax: new Vector3(0.25f, 0.4f, 0.25f), twinkle: true);

        private static ParticleSystem Ambient(Transform parent, string name, Material mat, int maxParticles, float rate,
            Vector2 lifetime, Vector2 size, Color colorA, Color colorB, Vector3 boxSize, Vector3 boxOffset,
            Vector3 velMin, Vector3 velMax, bool twinkle)
        {
            ParticleSystem ps = NewSystem(parent, name, mat, maxParticles, rate, lifetime);
            var main = ps.main;
            main.startSize = new ParticleSystem.MinMaxCurve(size.x, size.y);
            main.startColor = new ParticleSystem.MinMaxGradient(colorA, colorB);

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = boxSize;
            shape.position = boxOffset;

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(velMin.x, velMax.x);
            vel.y = new ParticleSystem.MinMaxCurve(velMin.y, velMax.y);
            vel.z = new ParticleSystem.MinMaxCurve(velMin.z, velMax.z);

            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = FadeInOut(0.2f, 0.75f);

            if (twinkle)
            {
                var sol = ps.sizeOverLifetime;
                sol.enabled = true;
                var curve = new AnimationCurve(new Keyframe(0f, 0.4f), new Keyframe(0.2f, 1f), new Keyframe(0.4f, 0.55f),
                    new Keyframe(0.6f, 1f), new Keyframe(0.8f, 0.6f), new Keyframe(1f, 0.2f));
                sol.size = new ParticleSystem.MinMaxCurve(1f, curve);
            }
            return ps;
        }

        /// <summary>Лиловая дымка: крупные плоские пятна над землёй; в ложбинах и над рекой видна, на возвышенностях прячется.</summary>
        private static ParticleSystem DuskMist(Transform parent, Material mat)
        {
            ParticleSystem ps = NewSystem(parent, "Dusk Mist", mat, maxParticles: 26, rate: 1.6f, lifetime: new Vector2(12f, 18f));
            var main = ps.main;
            main.startSize = new ParticleSystem.MinMaxCurve(9f, 17f);
            main.startColor = new ParticleSystem.MinMaxGradient(new Color(0.72f, 0.6f, 1f, 0.38f), new Color(0.58f, 0.52f, 0.92f, 0.28f));
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);

            var shape = ps.shape;
            shape.enabled = true;
            shape.shapeType = ParticleSystemShapeType.Box;
            shape.scale = new Vector3(72f, 0.8f, 56f);
            shape.position = new Vector3(0f, 0.6f, 6f);

            var vel = ps.velocityOverLifetime;
            vel.enabled = true;
            vel.space = ParticleSystemSimulationSpace.World;
            vel.x = new ParticleSystem.MinMaxCurve(0.15f, 0.45f);
            vel.y = new ParticleSystem.MinMaxCurve(0f, 0f);
            vel.z = new ParticleSystem.MinMaxCurve(-0.15f, 0.15f);

            var rot = ps.rotationOverLifetime;
            rot.enabled = true;
            rot.z = new ParticleSystem.MinMaxCurve(-0.06f, 0.06f);

            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = FadeInOut(0.3f, 0.65f);

            var r = ps.GetComponent<ParticleSystemRenderer>();
            r.renderMode = ParticleSystemRenderMode.HorizontalBillboard;
            r.sortingFudge = 40f; // дымка рисуется раньше остальных прозрачных эффектов
            r.maxParticleSize = 4f;
            return ps;
        }

        private static ParticleSystem NewSystem(Transform parent, string name, Material mat, int maxParticles, float rate, Vector2 lifetime)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            var ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);

            var main = ps.main;
            main.loop = true;
            main.prewarm = true;
            main.duration = 10f;
            main.startLifetime = new ParticleSystem.MinMaxCurve(lifetime.x, lifetime.y);
            main.startSpeed = 0f;
            main.maxParticles = maxParticles;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.playOnAwake = true;
            main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;

            var emission = ps.emission;
            emission.enabled = true;
            emission.rateOverTime = rate;

            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat;
            r.renderMode = ParticleSystemRenderMode.Billboard;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.lightProbeUsage = LightProbeUsage.Off;
            r.reflectionProbeUsage = ReflectionProbeUsage.Off;
            r.maxParticleSize = 0.5f;
            return ps;
        }

        private static ParticleSystem.MinMaxGradient FadeInOut(float inEnd, float outStart)
        {
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, inEnd), new GradientAlphaKey(1f, outStart), new GradientAlphaKey(0f, 1f) });
            return new ParticleSystem.MinMaxGradient(g);
        }

        // ================= Лучи солнца (Рассвет) =================

        private static void BuildSunShafts(Transform parent, Material mat)
        {
            Mesh quad = ShaftMesh();
            var rng = new System.Random(4242);
            float R() => (float)rng.NextDouble();

            // Ось луча — к солнцу; плоскость повёрнута к камере (она смотрит на север под ~55°).
            Vector3 toSun = -(SunRotation * Vector3.forward);
            Vector3 camDir = Quaternion.Euler(55f, 0f, 0f) * Vector3.forward;

            foreach (Vector2 p in ShaftSpots())
            {
                for (int i = 0; i < 2; i++)
                {
                    Vector2 jitter = new Vector2(R() * 2f - 1f, R() * 2f - 1f) * 3.5f;
                    Vector2 q = p + jitter;
                    float h = 15f + R() * 8f;
                    float w = 2.4f + R() * 2.6f;
                    Vector3 axis = (toSun + new Vector3(R() - 0.5f, 0f, R() - 0.5f) * 0.12f).normalized;
                    Vector3 normal = Vector3.ProjectOnPlane(-camDir, axis).normalized;

                    var go = new GameObject("Shaft");
                    go.transform.SetParent(parent, false);
                    go.transform.SetPositionAndRotation(new Vector3(q.x, ThreeFrontsLayout.Height(q) - 0.4f, q.y),
                        Quaternion.LookRotation(-normal, axis));
                    go.transform.localScale = new Vector3(w, h, 1f);
                    go.AddComponent<MeshFilter>().sharedMesh = quad;
                    var r = go.AddComponent<MeshRenderer>();
                    r.sharedMaterial = mat;
                    r.shadowCastingMode = ShadowCastingMode.Off;
                    r.receiveShadows = false;
                    r.lightProbeUsage = LightProbeUsage.Off;
                    r.reflectionProbeUsage = ReflectionProbeUsage.Off;
                    GameObjectUtility.SetStaticEditorFlags(go, StaticEditorFlags.BatchingStatic);
                }
            }
        }

        /// <summary>Поляны и открытые места стороны Рассвета, где солнце пробивается сквозь листву.</summary>
        private static IEnumerable<Vector2> ShaftSpots()
        {
            var spots = new List<Vector2>
            {
                ThreeFrontsLayout.AncientDawn + new Vector2(7f, 2f),
                ThreeFrontsLayout.FountainDawn + new Vector2(6f, 5f),
                new Vector2(-46f, -56f),
                new Vector2(-56f, -44f)
            };
            foreach (Vector2 camp in CampPositions())
                if (camp.x + camp.y < -18f)
                    spots.Add(camp);
            foreach (Vector2 s in ThreeFrontsLayout.Shrines)
                if (s.x + s.y < -18f)
                    spots.Add(s + new Vector2(2.5f, -2.5f));
            return spots;
        }

        private static Mesh ShaftMesh()
        {
            var mesh = new Mesh { name = "Atmo_Shaft" };
            mesh.SetVertices(new[]
            {
                new Vector3(-0.5f, 0f, 0f), new Vector3(0.5f, 0f, 0f), new Vector3(0.5f, 1f, 0f), new Vector3(-0.5f, 1f, 0f)
            });
            mesh.SetUVs(0, new[] { new Vector2(0, 0), new Vector2(1, 0), new Vector2(1, 1), new Vector2(0, 1) });
            mesh.SetColors(new[] { Color.white, Color.white, Color.white, Color.white }); // шейдер частиц умножает на цвет вершин
            mesh.SetTriangles(new[] { 0, 2, 1, 0, 3, 2 }, 0);
            mesh.RecalculateNormals();
            mesh.RecalculateBounds();
            return U.SaveMesh(mesh);
        }

        // ================= Свет сторон =================

        /// <summary>Мягкие пятна света без теней: тёплые у базы Рассвета, лиловые у базы и в лесу Сумрака.</summary>
        private static void BuildFactionLights(Transform parent)
        {
            Vector2 a = ThreeFrontsLayout.AncientDawn;
            var dawnSpots = new[] { a + new Vector2(9f, -4f), a + new Vector2(-4f, 9f), ThreeFrontsLayout.ShopDawn + new Vector2(2f, -2f) };
            foreach (Vector2 p in dawnSpots)
                PointLight(parent, "Dawn Glow", p, 3.5f, DawnLight, 13f, 0.9f);

            foreach (Vector2 p in dawnSpots)
                PointLight(parent, "Dusk Glow", ThreeFrontsLayout.MirrorPoint(p), 3.5f, DuskLight, 14f, 1.3f);

            foreach (Vector2 camp in CampPositions())
            {
                float side = camp.x + camp.y;
                if (side > 18f)
                    PointLight(parent, "Dusk Camp Glow", camp, 2.6f, DuskLight, 11f, 1.1f);
                else if (side < -18f)
                    PointLight(parent, "Dawn Camp Glow", camp, 3f, DawnLight, 10f, 0.55f);
            }
        }

        private static void PointLight(Transform parent, string name, Vector2 p, float height, Color color, float range, float intensity)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            go.transform.position = new Vector3(p.x, ThreeFrontsLayout.Height(p) + height, p.y);
            var l = go.AddComponent<Light>();
            l.type = LightType.Point;
            l.color = color;
            l.range = range;
            l.intensity = intensity;
            l.shadows = LightShadows.None;
            l.renderMode = LightRenderMode.Auto;
        }

        /// <summary>
        /// Кристаллы башен подсвечивают землю вокруг (свет гаснет при разрушении — StructureDestruction).
        /// Казармы стоят рядом с башнями — свой источник им не нужен (range 0 = убрать): точечные огни — основная цена атмосферы.
        /// </summary>
        private static void EnsureStructureLights()
        {
            var prefabs = new (string name, float range, float intensity)[]
            {
                ("Tower_Dawn", 8.5f, 1.2f), ("Tower_Dusk", 8.5f, 1.6f),
                ("Barracks_Melee_Dawn", 0f, 0f), ("Barracks_Melee_Dusk", 0f, 0f),
                ("Barracks_Ranged_Dawn", 0f, 0f), ("Barracks_Ranged_Dusk", 0f, 0f)
            };
            foreach (var (name, range, intensity) in prefabs)
            {
                string path = $"{MapAssetFactory.PrefabsDir}/{name}.prefab";
                if (AssetDatabase.LoadAssetAtPath<GameObject>(path) == null)
                    continue;
                GameObject contents = PrefabUtility.LoadPrefabContents(path);
                try
                {
                    Transform crystal = contents.transform.Find("Crystal");
                    Light light = null;
                    foreach (Transform t in contents.transform)
                        if (t.name == LightName && t.TryGetComponent(out light))
                            break;
                    if (range <= 0f)
                    {
                        if (light == null) continue; // finally выгрузит префаб
                        Object.DestroyImmediate(light.gameObject);
                        PrefabUtility.SaveAsPrefabAsset(contents, path);
                        continue;
                    }
                    if (light == null)
                    {
                        var go = new GameObject(LightName);
                        go.transform.SetParent(contents.transform, false);
                        light = go.AddComponent<Light>();
                    }
                    float y = crystal != null ? crystal.localPosition.y - 0.4f : 6f;
                    light.transform.localPosition = new Vector3(0f, y, 0f);
                    light.type = LightType.Point;
                    light.color = name.EndsWith("Dawn") ? MapAssetFactory.DawnGlow : MapAssetFactory.DuskGlow;
                    light.range = range;
                    light.intensity = intensity;
                    light.shadows = LightShadows.None;
                    PrefabUtility.SaveAsPrefabAsset(contents, path);
                }
                finally
                {
                    PrefabUtility.UnloadPrefabContents(contents);
                }
            }
        }

        // ================= Текстуры =================

        private static void EnsureTextures()
        {
            bool created = false;
            created |= WriteTexture(ShaftTex, 64, 256, (u, v) =>
            {
                float across = 1f - Mathf.Abs(u * 2f - 1f);
                across = across * across * (3f - 2f * across);
                float bottom = Mathf.SmoothStep(0f, 1f, v / 0.12f);
                float top = Mathf.Pow(1f - v, 1.6f);
                float streaks = 0.75f + 0.25f * Mathf.PerlinNoise(u * 6f + 3.1f, 0.5f);
                return across * bottom * top * streaks;
            });
            created |= WriteTexture(MistTex, 128, 128, (u, v) =>
            {
                float dx = u * 2f - 1f, dy = v * 2f - 1f;
                float d = Mathf.Sqrt(dx * dx + dy * dy);
                float radial = Mathf.Clamp01(1f - d);
                radial = radial * radial * (3f - 2f * radial);
                float n = Mathf.PerlinNoise(u * 3.2f + 11.3f, v * 3.2f + 5.7f) * 0.65f +
                          Mathf.PerlinNoise(u * 7.1f + 2.9f, v * 7.1f + 8.3f) * 0.35f;
                return radial * Mathf.Clamp01(n * 1.5f - 0.15f);
            });
            if (created)
                AssetDatabase.Refresh();
        }

        private static bool WriteTexture(string name, int w, int h, System.Func<float, float, float> alpha)
        {
            string path = $"{ArtImportSettings.FxDir}/{name}";
            if (File.Exists(path))
                return false;
            var tex = new Texture2D(w, h, TextureFormat.RGBA32, false);
            var pixels = new Color32[w * h];
            for (int y = 0; y < h; y++)
            for (int x = 0; x < w; x++)
            {
                byte a = (byte)Mathf.RoundToInt(Mathf.Clamp01(alpha((x + 0.5f) / w, (y + 0.5f) / h)) * 255f);
                pixels[y * w + x] = new Color32(255, 255, 255, a);
            }
            tex.SetPixels32(pixels);
            File.WriteAllBytes(path, tex.EncodeToPNG());
            Object.DestroyImmediate(tex);
            AssetDatabase.ImportAsset(path);
            return true;
        }

        // ================= Вспомогательное =================

        private static List<Vector2> CampPositions()
        {
            LastStand.Creeps.NeutralCampPlacement[] placements = null;
            var config = GameplayAssetBuilder.ExistingConfig;
            if (config != null && config.neutrals != null && config.neutrals.camps != null && config.neutrals.camps.Length > 0)
                placements = config.neutrals.camps;
            if (placements == null)
                placements = LastStand.Creeps.NeutralSettings.DefaultCamps();
            var result = new List<Vector2>(placements.Length);
            foreach (var c in placements)
                result.Add(c.position);
            return result;
        }

        private static Transform Child(Transform parent, string name)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent, false);
            return go.transform;
        }

        private static void SetArray(SerializedProperty prop, params Object[] values)
        {
            prop.arraySize = values.Length;
            for (int i = 0; i < values.Length; i++)
                prop.GetArrayElementAtIndex(i).objectReferenceValue = values[i];
        }

        private static void WriteLook(SerializedProperty p, FactionAtmosphere.Look look)
        {
            p.FindPropertyRelative("sunColor").colorValue = look.sunColor;
            p.FindPropertyRelative("sunIntensity").floatValue = look.sunIntensity;
            p.FindPropertyRelative("ambientSky").colorValue = look.ambientSky;
            p.FindPropertyRelative("ambientEquator").colorValue = look.ambientEquator;
            p.FindPropertyRelative("ambientGround").colorValue = look.ambientGround;
            p.FindPropertyRelative("fogColor").colorValue = look.fogColor;
            p.FindPropertyRelative("fogStart").floatValue = look.fogStart;
            p.FindPropertyRelative("fogEnd").floatValue = look.fogEnd;
        }
    }
}
