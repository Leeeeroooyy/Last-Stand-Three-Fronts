using System;
using LastStand.Core;
using LastStand.Map;
using LastStand.Units;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using U = LastStand.EditorTools.Gameplay.EditorAssetUtil;

namespace LastStand.EditorTools.Gameplay
{
    /// <summary>
    /// Собирает префабы визуальных эффектов из систем частиц (Prefabs/VFX).
    /// Художник может заменить любой префаб своим — ссылки в способностях останутся.
    /// </summary>
    public sealed class VfxFactory
    {
        public GameObject HitSpark, FireBurst, LanceProjectile, LeapTakeoff, LeapLand, AegisAura, SunfallTelegraph,
            SunfallImpact, Burn, Stun, StructureDestroyed, UnitDeath, GoldDrop;
        /// <summary>Эффекты способностей лесных крипов.</summary>
        public GameObject NeutralHeal, SporeCloud, SpikeBurst;
        /// <summary>Погода: метка будущего удара молнии (масштаб = радиус) и сам удар.</summary>
        public GameObject LightningMark, LightningStrike;
        /// <summary>Свиток телепортации: канал у героя, столб в точке прибытия, вспышка прибытия, метка над башней.</summary>
        public GameObject TeleportChannel, TeleportDestination, TeleportArrive, TeleportMarker;
        public GameObject CreepProjectileDawn, CreepProjectileDusk, TowerProjectileDawn, TowerProjectileDusk;
        public Mesh GroundQuad;

        private Material softAdd, softAlpha, streakAdd, ringAdd, starAdd, glyphQuad, auraQuad, trailAdd;
        private Mesh crystal, rock;
        private Material rockMat;

        // Палитра эффектов
        private static readonly Color Sun = new Color(1f, 0.82f, 0.45f);
        private static readonly Color SunHot = new Color(1f, 0.95f, 0.8f);
        private static readonly Color Fire = new Color(1f, 0.48f, 0.16f);
        private static readonly Color Ember = new Color(0.9f, 0.22f, 0.08f);
        private static readonly Color Dust = new Color(0.55f, 0.5f, 0.43f, 0.55f);
        private static readonly Color DuskGlow = new Color(0.72f, 0.38f, 1f);

        public static VfxFactory Build()
        {
            var f = new VfxFactory();
            f.LoadShared();
            f.BuildAll();
            return f;
        }

        private void LoadShared()
        {
            softAdd = U.Particle("M_FX_Soft_Add", U.FxTexture("fx_soft.png"));
            softAlpha = U.Particle("M_FX_Soft_Alpha", U.FxTexture("fx_soft.png"), additive: false);
            streakAdd = U.Particle("M_FX_Streak_Add", U.FxTexture("fx_streak.png"));
            ringAdd = U.Particle("M_FX_Ring_Add", U.FxTexture("fx_ring.png"));
            starAdd = U.Particle("M_FX_Star_Add", U.FxTexture("fx_star.png"));
            trailAdd = U.Particle("M_FX_Trail_Add", U.FxTexture("fx_soft.png"));
            glyphQuad = U.Indicator("M_FX_SunGlyph", U.FxTexture("fx_glyph.png"), new Color(1f, 0.72f, 0.3f, 0.95f), onTop: true, additive: true);
            auraQuad = U.Indicator("M_FX_AegisRing", U.FxTexture("sel_ring.png"), new Color(1f, 0.82f, 0.45f, 0.8f), onTop: false, additive: true);

            crystal = AssetDatabase.LoadAssetAtPath<Mesh>("Assets/_Project/Art/Generated/Meshes/Crystal_Small.asset");
            rock = AssetDatabase.LoadAssetAtPath<Mesh>("Assets/_Project/Art/Generated/Meshes/Rock_A.asset");
            rockMat = AssetDatabase.LoadAssetAtPath<Material>("Assets/_Project/Art/Generated/Materials/M_Rock.mat");

            GroundQuad = new Mesh { name = "GroundQuad" };
            GroundQuad.SetVertices(new[]
            {
                new Vector3(-0.5f, 0f, -0.5f), new Vector3(-0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, 0.5f), new Vector3(0.5f, 0f, -0.5f)
            });
            GroundQuad.SetUVs(0, new[] { new Vector2(0, 0), new Vector2(0, 1), new Vector2(1, 1), new Vector2(1, 0) });
            GroundQuad.SetTriangles(new[] { 0, 1, 2, 0, 2, 3 }, 0);
            GroundQuad.RecalculateNormals();
            GroundQuad.RecalculateBounds();
            GroundQuad = U.SaveMesh(GroundQuad);
        }

        private void BuildAll()
        {
            HitSpark = Save(BuildHitSpark());
            FireBurst = Save(BuildFireBurst());
            LanceProjectile = Save(BuildLance());
            LeapTakeoff = Save(BuildTakeoff());
            LeapLand = Save(BuildLand());
            AegisAura = Save(BuildAegis());
            SunfallTelegraph = Save(BuildTelegraph());
            SunfallImpact = Save(BuildSunfall());
            Burn = Save(BuildBurn());
            Stun = Save(BuildStun());
            StructureDestroyed = Save(BuildStructureDestroyed());
            UnitDeath = Save(BuildUnitDeath());
            GoldDrop = Save(BuildGoldDrop());
            NeutralHeal = Save(BuildNeutralHeal());
            SporeCloud = Save(BuildSporeCloud());
            SpikeBurst = Save(BuildSpikeBurst());
            LightningMark = Save(BuildLightningMark());
            LightningStrike = Save(BuildLightningStrike());
            TeleportChannel = Save(BuildTeleportChannel());
            TeleportDestination = Save(BuildTeleportDestination());
            TeleportArrive = Save(BuildTeleportArrive());
            TeleportMarker = Save(BuildTeleportMarker());
            CreepProjectileDawn = Save(BuildOrb("VFX_Projectile_Creep_Dawn", Sun, 0.22f, 0.22f, false));
            CreepProjectileDusk = Save(BuildOrb("VFX_Projectile_Creep_Dusk", DuskGlow, 0.22f, 0.22f, false));
            TowerProjectileDawn = Save(BuildOrb("VFX_Projectile_Tower_Dawn", Sun, 0.42f, 0.4f, true));
            TowerProjectileDusk = Save(BuildOrb("VFX_Projectile_Tower_Dusk", DuskGlow, 0.42f, 0.4f, true));
        }

        private static GameObject Save(GameObject go) => U.SavePrefab(go, U.VfxPrefabDir);

        // ================= Золото за добивание =================

        /// <summary>
        /// Монеты: фонтанчик над убитым юнитом, затем полёт к герою (GoldCoinFlight).
        /// Частицы испускаются вручную (Emit) — их число зависит от награды.
        /// </summary>
        private GameObject BuildGoldDrop()
        {
            Material coin = U.Particle("M_FX_Coin", CoinTexture(), additive: false);
            coin.SetColor("_BaseColor", new Color(1.35f, 1.3f, 1.2f, 1f)); // чуть выше 1 — монеты слегка ловят bloom
            EditorUtility.SetDirty(coin);

            var root = Root("VFX_GoldDrop", 1.8f);
            ParticleSystem coins = PS(root, "Coins", coin, ps =>
            {
                var m = ps.main;
                m.playOnAwake = false;
                m.startLifetime = Range(1.4f, 1.6f);
                m.startSpeed = Range(4.5f, 7f);
                m.startSize = Range(0.42f, 0.55f);
                m.gravityModifier = 1.6f;
                m.maxParticles = 16;
                var shape = ps.shape;
                shape.enabled = true;
                shape.shapeType = ParticleSystemShapeType.Cone;
                shape.angle = 38f;
                shape.radius = 0.25f;
                shape.rotation = new Vector3(-90f, 0f, 0f); // конус вверх

                // «Переворот» монеты: ширина спрайта качается, у каждой монеты своя фаза.
                var sol = ps.sizeOverLifetime;
                sol.enabled = true;
                sol.separateAxes = true;
                sol.x = new ParticleSystem.MinMaxCurve(1f, Flip(0f), Flip(0.5f));
                sol.y = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Constant(0f, 1f, 1f));
                sol.z = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Constant(0f, 1f, 1f));

                var col = ps.colorOverLifetime;
                col.enabled = true;
                var g = new Gradient();
                g.SetKeys(new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                    new[] { new GradientAlphaKey(1f, 0f), new GradientAlphaKey(1f, 0.85f), new GradientAlphaKey(0f, 1f) });
                col.color = g;
            });
            coins.GetComponent<ParticleSystemRenderer>().sortingFudge = -20f; // поверх прочих эффектов на месте смерти

            // Короткая золотая вспышка в момент добивания.
            Flash(root, 1.1f, new Color(1f, 0.82f, 0.35f, 0.7f), 0.14f);

            var flight = root.AddComponent<LastStand.Economy.GoldCoinFlight>();
            var so = new SerializedObject(flight);
            so.FindProperty("coins").objectReferenceValue = coins;
            so.ApplyModifiedPropertiesWithoutUndo();
            return root;
        }

        private static AnimationCurve Flip(float phase)
        {
            var keys = new Keyframe[13];
            for (int i = 0; i < keys.Length; i++)
            {
                float t = i / (keys.Length - 1f);
                keys[i] = new Keyframe(t, 0.25f + 0.75f * Mathf.Abs(Mathf.Cos((t * 5f + phase) * Mathf.PI)));
            }
            return new AnimationCurve(keys);
        }

        /// <summary>Процедурная монета: ободок, гурт, внутреннее кольцо и блик (fx_coin.png, создаётся один раз).</summary>
        private static Texture2D CoinTexture()
        {
            const string name = "fx_coin.png";
            string path = $"{ArtImportSettings.FxDir}/{name}";
            if (!System.IO.File.Exists(path))
            {
                const int size = 64;
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                var px = new Color32[size * size];
                Color rim = new Color(0.72f, 0.45f, 0.1f), face = new Color(1f, 0.8f, 0.28f), deep = new Color(0.86f, 0.6f, 0.16f);
                for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    float u = (x + 0.5f) / size * 2f - 1f, v = (y + 0.5f) / size * 2f - 1f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    float a = Mathf.Clamp01((0.94f - r) * size * 0.5f);
                    Color c = r > 0.76f ? rim : face;
                    if (r > 0.52f && r < 0.6f) c = deep;                              // внутреннее кольцо
                    if (r > 0.8f && Mathf.Repeat(Mathf.Atan2(v, u) * 12f, 1f) < 0.5f) // насечки по гурту
                        c = Color.Lerp(c, rim * 0.8f, 0.6f);
                    c = Color.Lerp(c, c * 0.72f, Mathf.Clamp01(-(u + v) * 0.5f + 0.2f)); // тень к нижнему левому краю
                    float hl = Mathf.Clamp01(1f - Vector2.Distance(new Vector2(u, v), new Vector2(-0.32f, 0.38f)) / 0.32f);
                    c = Color.Lerp(c, new Color(1f, 0.97f, 0.82f), hl * hl * 0.9f);  // блик
                    c.a = a;
                    px[y * size + x] = c;
                }
                tex.SetPixels32(px);
                System.IO.File.WriteAllBytes(path, tex.EncodeToPNG());
                UnityEngine.Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(path);
            }
            return U.FxTexture(name);
        }

        // ================= Помощники частиц =================

        private static GameObject Root(string name, float lifetime)
        {
            var go = new GameObject(name);
            if (lifetime >= 0f)
                go.AddComponent<VfxLifetime>().Lifetime = lifetime;
            return go;
        }

        private static ParticleSystem PS(GameObject parent, string name, Material mat, Action<ParticleSystem> setup,
            ParticleSystemRenderMode mode = ParticleSystemRenderMode.Billboard)
        {
            var go = new GameObject(name);
            go.transform.SetParent(parent.transform, false);
            var ps = go.AddComponent<ParticleSystem>();
            var r = go.GetComponent<ParticleSystemRenderer>();
            r.sharedMaterial = mat;
            r.renderMode = mode;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.sortMode = ParticleSystemSortMode.Distance;
            if (mode == ParticleSystemRenderMode.Stretch)
            {
                r.velocityScale = 0.06f;
                r.lengthScale = 1.6f;
            }

            var main = ps.main;
            main.playOnAwake = true;
            main.loop = false;
            main.duration = 1f;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            main.simulationSpace = ParticleSystemSimulationSpace.World;
            main.startSpeed = 0f;
            main.startLifetime = 1f;
            main.maxParticles = 200;
            var em = ps.emission;
            em.rateOverTime = 0f;
            var shape = ps.shape;
            shape.enabled = false;
            setup(ps);
            return ps;
        }

        private static void Burst(ParticleSystem ps, int count, float time = 0f)
        {
            var em = ps.emission;
            em.SetBursts(new[] { new ParticleSystem.Burst(time, (short)count) });
        }

        private static ParticleSystem.MinMaxGradient Fade(Color a, Color b) => new ParticleSystem.MinMaxGradient(Grad(a, b));

        private static Gradient Grad(Color a, Color b, float fadeIn = 0.05f)
        {
            var g = new Gradient();
            g.SetKeys(
                new[] { new GradientColorKey(a, 0f), new GradientColorKey(b, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(a.a, fadeIn), new GradientAlphaKey(b.a * 0.6f, 0.6f), new GradientAlphaKey(0f, 1f) });
            return g;
        }

        private static void ColorOverLife(ParticleSystem ps, Color a, Color b, float fadeIn = 0.05f)
        {
            var col = ps.colorOverLifetime;
            col.enabled = true;
            col.color = new ParticleSystem.MinMaxGradient(Grad(a, b, fadeIn));
        }

        private static void SizeOverLife(ParticleSystem ps, float start, float end, float peak = -1f)
        {
            var sol = ps.sizeOverLifetime;
            sol.enabled = true;
            AnimationCurve c = peak > 0f
                ? new AnimationCurve(new Keyframe(0f, start), new Keyframe(peak, 1f), new Keyframe(1f, end))
                : AnimationCurve.EaseInOut(0f, start, 1f, end);
            sol.size = new ParticleSystem.MinMaxCurve(1f, c);
        }

        private static ParticleSystem.MinMaxCurve Range(float a, float b) => new ParticleSystem.MinMaxCurve(a, b);

        private static void Sphere(ParticleSystem ps, float radius)
        {
            var s = ps.shape;
            s.enabled = true;
            s.shapeType = ParticleSystemShapeType.Sphere;
            s.radius = radius;
        }

        private static void Circle(ParticleSystem ps, float radius, float thickness = 1f)
        {
            var s = ps.shape;
            s.enabled = true;
            s.shapeType = ParticleSystemShapeType.Circle;
            s.radius = radius;
            s.radiusThickness = thickness;
            s.rotation = new Vector3(-90f, 0f, 0f); // плоскость XZ, частицы разлетаются горизонтально
        }

        private static void Cone(ParticleSystem ps, float angle, float radius)
        {
            var s = ps.shape;
            s.enabled = true;
            s.shapeType = ParticleSystemShapeType.Cone;
            s.angle = angle;
            s.radius = radius;
            s.rotation = new Vector3(-90f, 0f, 0f); // вверх
        }

        private ParticleSystem Flash(GameObject root, float size, Color color, float life = 0.18f)
        {
            return PS(root, "Flash", softAdd, ps =>
            {
                var m = ps.main;
                m.startLifetime = life;
                m.startSize = size;
                m.startColor = color;
                Burst(ps, 1);
                SizeOverLife(ps, 0.6f, 1.3f);
                ColorOverLife(ps, color, color, 0.01f);
            });
        }

        private ParticleSystem Sparks(GameObject root, int count, float speedMin, float speedMax, Color color, float life = 0.35f, float gravity = 0.6f)
        {
            return PS(root, "Sparks", streakAdd, ps =>
            {
                var m = ps.main;
                m.startLifetime = Range(life * 0.6f, life);
                m.startSpeed = Range(speedMin, speedMax);
                m.startSize = Range(0.12f, 0.24f);
                m.startColor = color;
                m.gravityModifier = gravity;
                Burst(ps, count);
                Sphere(ps, 0.15f);
                ColorOverLife(ps, SunHot, color, 0.01f);
                SizeOverLife(ps, 1f, 0.2f);
            }, ParticleSystemRenderMode.Stretch);
        }

        private ParticleSystem GroundRing(GameObject root, float endSize, Color color, float life = 0.45f)
        {
            return PS(root, "Shockwave", ringAdd, ps =>
            {
                var m = ps.main;
                m.startLifetime = life;
                m.startSize = endSize;
                m.startColor = color;
                Burst(ps, 1);
                var sol = ps.sizeOverLifetime;
                sol.enabled = true;
                sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.08f, 0f, 4f), new Keyframe(1f, 1f, 0f, 0f)));
                ColorOverLife(ps, color, color, 0.01f);
            }, ParticleSystemRenderMode.HorizontalBillboard);
        }

        private ParticleSystem DustPuff(GameObject root, int count, float radius, float speed, float size, float life = 0.9f)
        {
            return PS(root, "Dust", softAlpha, ps =>
            {
                var m = ps.main;
                m.startLifetime = Range(life * 0.7f, life);
                m.startSpeed = Range(speed * 0.5f, speed);
                m.startSize = Range(size * 0.6f, size);
                m.startColor = Dust;
                m.startRotation = Range(0f, Mathf.PI * 2f);
                Burst(ps, count);
                Circle(ps, radius);
                var lim = ps.limitVelocityOverLifetime;
                lim.enabled = true;
                lim.dampen = 0.25f;
                lim.limit = 0.5f;
                SizeOverLife(ps, 0.6f, 1.5f);
                ColorOverLife(ps, Dust, Dust * new Color(1f, 1f, 1f, 0.6f), 0.1f);
            });
        }

        // ================= Эффекты =================

        private GameObject BuildHitSpark()
        {
            var root = Root("VFX_HitSpark", 0.7f);
            Flash(root, 0.9f, SunHot * new Color(1f, 1f, 1f, 0.8f), 0.12f);
            Sparks(root, 8, 3f, 7f, Sun, 0.3f, 0.3f);
            return root;
        }

        private GameObject BuildFireBurst()
        {
            var root = Root("VFX_FireBurst", 1.2f);
            Flash(root, 2.2f, new Color(1f, 0.75f, 0.4f, 0.9f));
            PS(root, "Flames", softAdd, ps =>
            {
                var m = ps.main;
                m.startLifetime = Range(0.3f, 0.55f);
                m.startSpeed = Range(1.5f, 3.5f);
                m.startSize = Range(0.5f, 0.9f);
                m.startColor = Fire;
                Burst(ps, 14);
                Sphere(ps, 0.3f);
                SizeOverLife(ps, 1f, 0.1f);
                ColorOverLife(ps, new Color(1f, 0.85f, 0.5f, 1f), Ember);
            });
            Sparks(root, 16, 4f, 9f, Fire, 0.55f, 0.4f);
            return root;
        }

        private GameObject BuildLance()
        {
            var root = Root("VFX_SolarLance", -1f);
            // кристаллическое остриё вдоль +Z
            if (crystal != null)
            {
                var tip = new GameObject("Spear");
                tip.transform.SetParent(root.transform, false);
                tip.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                tip.transform.localScale = new Vector3(0.32f, 1.5f, 0.32f);
                tip.AddComponent<MeshFilter>().sharedMesh = crystal;
                var mr = tip.AddComponent<MeshRenderer>();
                mr.sharedMaterial = U.Lit("M_FX_LanceCore", SunHot, 0.8f, 0f, new Color(1f, 0.7f, 0.3f), 3.5f);
                mr.shadowCastingMode = ShadowCastingMode.Off;
            }
            PS(root, "Core", softAdd, ps =>
            {
                var m = ps.main;
                m.loop = true;
                m.simulationSpace = ParticleSystemSimulationSpace.Local;
                m.startLifetime = 0.12f;
                m.startSize = 1.8f;
                m.startColor = new Color(1f, 0.78f, 0.4f, 0.7f);
                var em = ps.emission;
                em.rateOverTime = 40f;
            });
            PS(root, "FireTrail", softAdd, ps =>
            {
                var m = ps.main;
                m.loop = true;
                m.startLifetime = Range(0.25f, 0.45f);
                m.startSize = Range(0.5f, 0.85f);
                m.startColor = Fire;
                var em = ps.emission;
                em.rateOverTime = 90f;
                Sphere(ps, 0.2f);
                SizeOverLife(ps, 1f, 0f);
                ColorOverLife(ps, new Color(1f, 0.9f, 0.6f, 1f), Ember);
            });
            PS(root, "Embers", streakAdd, ps =>
            {
                var m = ps.main;
                m.loop = true;
                m.startLifetime = Range(0.3f, 0.6f);
                m.startSpeed = Range(0.5f, 2f);
                m.startSize = Range(0.06f, 0.14f);
                m.startColor = Sun;
                var em = ps.emission;
                em.rateOverTime = 50f;
                Sphere(ps, 0.35f);
                ColorOverLife(ps, SunHot, Fire);
            }, ParticleSystemRenderMode.Stretch);
            var trail = root.AddComponent<TrailRenderer>();
            trail.sharedMaterial = trailAdd;
            trail.time = 0.22f;
            trail.widthCurve = new AnimationCurve(new Keyframe(0f, 0.9f), new Keyframe(1f, 0f));
            trail.colorGradient = Grad(new Color(1f, 0.85f, 0.5f, 0.9f), new Color(1f, 0.4f, 0.1f, 0f), 0.001f);
            trail.shadowCastingMode = ShadowCastingMode.Off;
            trail.minVertexDistance = 0.2f;
            return root;
        }

        private GameObject BuildTakeoff()
        {
            var root = Root("VFX_LeapTakeoff", 1.2f);
            DustPuff(root, 10, 0.5f, 3f, 1f, 0.7f);
            GroundRing(root, 3.2f, new Color(1f, 0.8f, 0.45f, 0.6f), 0.35f);
            return root;
        }

        private GameObject BuildLand()
        {
            var root = Root("VFX_LeapLand", 1.6f);
            Flash(root, 3.5f, new Color(1f, 0.8f, 0.45f, 0.75f), 0.2f);
            GroundRing(root, 7f, new Color(1f, 0.82f, 0.45f, 0.95f), 0.5f);
            DustPuff(root, 16, 1.2f, 5f, 1.4f);
            Sparks(root, 22, 5f, 10f, Sun, 0.5f, 1f);
            return root;
        }

        private GameObject BuildAegis()
        {
            var root = Root("VFX_SunAegis", -1f);
            var ring = new GameObject("Ring");
            ring.transform.SetParent(root.transform, false);
            ring.transform.localPosition = Vector3.up * 0.06f;
            ring.transform.localScale = new Vector3(2.4f, 1f, 2.4f);
            ring.AddComponent<MeshFilter>().sharedMesh = GroundQuad;
            var mr = ring.AddComponent<MeshRenderer>();
            mr.sharedMaterial = auraQuad;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            var spin = ring.AddComponent<CrystalFloat>();
            SetSpin(spin, 50f, 0f);

            PS(root, "Motes", softAdd, ps =>
            {
                var m = ps.main;
                m.loop = true;
                m.startLifetime = Range(0.9f, 1.4f);
                m.startSpeed = 0f;
                m.startSize = Range(0.1f, 0.2f);
                m.startColor = Sun;
                var em = ps.emission;
                em.rateOverTime = 16f;
                Circle(ps, 0.8f, 0f);
                var vel = ps.velocityOverLifetime;
                vel.enabled = true;
                vel.space = ParticleSystemSimulationSpace.Local;
                vel.y = Range(0.8f, 1.8f);
                vel.x = Range(0f, 0f);
                vel.z = Range(0f, 0f);
                ColorOverLife(ps, SunHot, Sun, 0.2f);
            });
            PS(root, "Shimmer", softAdd, ps =>
            {
                var m = ps.main;
                m.loop = true;
                m.simulationSpace = ParticleSystemSimulationSpace.Local;
                m.startLifetime = 0.8f;
                m.startSize = Range(0.9f, 1.4f);
                m.startColor = new Color(1f, 0.75f, 0.35f, 0.18f);
                var em = ps.emission;
                em.rateOverTime = 7f;
                Sphere(ps, 0.4f);
                ps.transform.localPosition = Vector3.up * 1.1f;
                ColorOverLife(ps, new Color(1f, 0.8f, 0.4f, 0.22f), new Color(1f, 0.6f, 0.2f, 0.1f), 0.3f);
            });
            return root;
        }

        private GameObject BuildTelegraph()
        {
            // Диаметр 2 м при масштабе 1 — ability масштабирует по радиусу.
            var root = Root("VFX_SunfallTelegraph", -1f);
            var glyph = new GameObject("Glyph");
            glyph.transform.SetParent(root.transform, false);
            glyph.transform.localPosition = Vector3.up * 0.05f;
            glyph.transform.localScale = new Vector3(2f, 1f, 2f);
            glyph.AddComponent<MeshFilter>().sharedMesh = GroundQuad;
            var mr = glyph.AddComponent<MeshRenderer>();
            mr.sharedMaterial = glyphQuad;
            mr.shadowCastingMode = ShadowCastingMode.Off;
            SetSpin(glyph.AddComponent<CrystalFloat>(), 45f, 0f);

            PS(root, "Gather", softAdd, ps =>
            {
                var m = ps.main;
                m.loop = true;
                m.simulationSpace = ParticleSystemSimulationSpace.Local;
                m.startLifetime = 0.6f;
                m.startSpeed = -1.6f;
                m.startSize = Range(0.08f, 0.16f);
                m.startColor = Sun;
                var em = ps.emission;
                em.rateOverTime = 50f;
                Circle(ps, 1f, 0f);
                ColorOverLife(ps, Sun, SunHot, 0.2f);
            });
            PS(root, "Beam", softAdd, ps =>
            {
                var m = ps.main;
                m.loop = true;
                m.simulationSpace = ParticleSystemSimulationSpace.Local;
                m.startLifetime = 0.5f;
                m.startSize3D = true;
                m.startSizeX = 0.35f;
                m.startSizeY = 9f;
                m.startSizeZ = 1f;
                m.startColor = new Color(1f, 0.8f, 0.45f, 0.25f);
                var em = ps.emission;
                em.rateOverTime = 6f;
                ps.transform.localPosition = Vector3.up * 4.5f;
                ColorOverLife(ps, new Color(1f, 0.85f, 0.5f, 0.3f), new Color(1f, 0.6f, 0.2f, 0.1f), 0.3f);
            }, ParticleSystemRenderMode.VerticalBillboard);
            return root;
        }

        private GameObject BuildSunfall()
        {
            // Рассчитан на радиус 4 м при масштабе 1.
            var root = Root("VFX_SunfallImpact", 2.6f);
            PS(root, "Pillar", softAdd, ps =>
            {
                var m = ps.main;
                m.startLifetime = 0.55f;
                m.startSize3D = true;
                m.startSizeX = 4.4f;
                m.startSizeY = 26f;
                m.startSizeZ = 1f;
                m.startColor = new Color(1f, 0.88f, 0.6f, 1f);
                Burst(ps, 1);
                ps.transform.localPosition = Vector3.up * 11f;
                var sol = ps.sizeOverLifetime;
                sol.enabled = true;
                sol.separateAxes = true;
                sol.x = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0.1f)));
                sol.y = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Constant(0f, 1f, 1f));
                sol.z = new ParticleSystem.MinMaxCurve(1f, AnimationCurve.Constant(0f, 1f, 1f));
                ColorOverLife(ps, SunHot, Sun, 0.01f);
            }, ParticleSystemRenderMode.VerticalBillboard);
            Flash(root, 9f, new Color(1f, 0.82f, 0.5f, 0.85f), 0.3f);
            GroundRing(root, 10f, new Color(1f, 0.75f, 0.35f, 1f), 0.6f);
            PS(root, "Flames", softAdd, ps =>
            {
                var m = ps.main;
                m.startLifetime = Range(0.5f, 0.9f);
                m.startSpeed = Range(1f, 4f);
                m.startSize = Range(1f, 1.8f);
                m.startColor = Fire;
                Burst(ps, 30);
                Circle(ps, 3f);
                var vel = ps.velocityOverLifetime;
                vel.enabled = true;
                vel.space = ParticleSystemSimulationSpace.World;
                vel.x = Range(0f, 0f);
                vel.z = Range(0f, 0f);
                vel.y = Range(1.5f, 3.5f);
                SizeOverLife(ps, 1f, 0.2f);
                ColorOverLife(ps, new Color(1f, 0.9f, 0.6f, 1f), Ember);
            });
            Sparks(root, 50, 6f, 14f, Sun, 0.9f, 1.2f);
            DustPuff(root, 20, 3f, 6f, 2.4f, 1.4f);
            return root;
        }

        private GameObject BuildBurn()
        {
            var root = Root("VFX_Burn", -1f);
            PS(root, "Flames", softAdd, ps =>
            {
                var m = ps.main;
                m.loop = true;
                m.startLifetime = Range(0.35f, 0.6f);
                m.startSpeed = 0f;
                m.startSize = Range(0.25f, 0.45f);
                m.startColor = Fire;
                var em = ps.emission;
                em.rateOverTime = 22f;
                Sphere(ps, 0.35f);
                var vel = ps.velocityOverLifetime;
                vel.enabled = true;
                vel.space = ParticleSystemSimulationSpace.World;
                vel.x = Range(0f, 0f);
                vel.z = Range(0f, 0f);
                vel.y = Range(0.8f, 1.6f);
                SizeOverLife(ps, 1f, 0f);
                ColorOverLife(ps, new Color(1f, 0.85f, 0.5f, 1f), Ember);
            });
            return root;
        }

        // ---------- Лесные крипы ----------

        private static readonly Color Leaf = new Color(0.55f, 1f, 0.45f);
        private static readonly Color Spore = new Color(0.62f, 0.78f, 0.3f, 0.6f);

        /// <summary>Лечение шамана: зелёная вспышка и поднимающиеся искры на цели.</summary>
        private GameObject BuildNeutralHeal()
        {
            var root = Root("VFX_NeutralHeal", 1.4f);
            Flash(root, 1.8f, new Color(0.5f, 1f, 0.45f, 0.7f), 0.25f);
            PS(root, "Motes", softAdd, ps =>
            {
                var m = ps.main;
                m.startLifetime = Range(0.7f, 1.1f);
                m.startSize = Range(0.12f, 0.24f);
                m.startColor = Leaf;
                Burst(ps, 18);
                Circle(ps, 0.55f, 0.2f);
                var vel = ps.velocityOverLifetime;
                vel.enabled = true;
                vel.space = ParticleSystemSimulationSpace.World;
                vel.x = Range(0f, 0f);
                vel.z = Range(0f, 0f);
                vel.y = Range(1.4f, 2.6f);
                SizeOverLife(ps, 1f, 0f);
                ColorOverLife(ps, new Color(0.8f, 1f, 0.6f, 1f), new Color(0.3f, 0.9f, 0.3f, 0f), 0.1f);
            });
            return root;
        }

        /// <summary>Облако спор: зеленоватая пыль у земли (масштаб 1 ≈ радиус 2,5 м).</summary>
        private GameObject BuildSporeCloud()
        {
            var root = Root("VFX_SporeCloud", 2.2f);
            PS(root, "Spores", softAlpha, ps =>
            {
                var m = ps.main;
                m.startLifetime = Range(1.2f, 1.9f);
                m.startSpeed = Range(0.6f, 2.2f);
                m.startSize = Range(1f, 1.8f);
                m.startColor = Spore;
                Burst(ps, 22);
                Sphere(ps, 0.6f);
                var vel = ps.velocityOverLifetime;
                vel.enabled = true;
                vel.space = ParticleSystemSimulationSpace.World;
                vel.x = Range(0f, 0f);
                vel.z = Range(0f, 0f);
                vel.y = Range(0.2f, 0.6f);
                SizeOverLife(ps, 0.6f, 1.3f, 0.4f);
                ColorOverLife(ps, Spore, new Color(0.5f, 0.65f, 0.25f, 0f), 0.1f);
            });
            PS(root, "Specks", softAdd, ps =>
            {
                var m = ps.main;
                m.startLifetime = Range(0.8f, 1.4f);
                m.startSpeed = Range(1.5f, 3.5f);
                m.startSize = Range(0.06f, 0.12f);
                m.startColor = new Color(0.85f, 1f, 0.45f);
                Burst(ps, 30);
                Sphere(ps, 0.4f);
                ColorOverLife(ps, new Color(0.9f, 1f, 0.5f, 1f), new Color(0.6f, 0.9f, 0.3f, 0f));
            });
            return root;
        }

        /// <summary>Взрыв шипов слизня: разлетающиеся острые искры и пыль.</summary>
        private GameObject BuildSpikeBurst()
        {
            var root = Root("VFX_SpikeBurst", 1.2f);
            Flash(root, 2.4f, new Color(0.7f, 1f, 0.5f, 0.6f), 0.15f);
            GroundRing(root, 5f, new Color(0.6f, 0.95f, 0.45f, 0.8f), 0.35f);
            Sparks(root, 26, 6f, 11f, new Color(0.9f, 1f, 0.8f), 0.35f, 0.8f);
            DustPuff(root, 10, 0.6f, 3f, 1f, 0.7f);
            return root;
        }

        // ---------- Свиток телепортации ----------

        private static readonly Color Portal = new Color(0.55f, 0.82f, 1f);
        private static readonly Color PortalCore = new Color(0.88f, 0.96f, 1f);

        /// <summary>Зацикленные эффекты свитка должны идти и вне кадра (их видят на другом конце карты).</summary>
        private static void AlwaysSimulate(GameObject root)
        {
            foreach (ParticleSystem ps in root.GetComponentsInChildren<ParticleSystem>())
            {
                var main = ps.main;
                main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            }
        }

        /// <summary>Канал у героя: вращающееся кольцо и поднимающиеся искры.</summary>
        private GameObject BuildTeleportChannel()
        {
            var root = Root("VFX_TeleportChannel", -1f);
            PS(root, "Ring", ringAdd, ps =>
            {
                var m = ps.main;
                m.loop = true;
                m.simulationSpace = ParticleSystemSimulationSpace.Local;
                m.startLifetime = 0.7f;
                m.startSize = 2.8f;
                m.startColor = new Color(0.72f, 0.9f, 1f, 1f);
                var em = ps.emission;
                em.rateOverTime = 4f;
                var sol = ps.sizeOverLifetime;
                sol.enabled = true;
                sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1.15f), new Keyframe(1f, 0.55f)));
                ColorOverLife(ps, Portal, new Color(0.5f, 0.75f, 1f, 0f), 0.15f);
            }, ParticleSystemRenderMode.HorizontalBillboard);
            PS(root, "Rise", softAdd, ps =>
            {
                var m = ps.main;
                m.loop = true;
                m.simulationSpace = ParticleSystemSimulationSpace.World;
                m.startLifetime = Range(0.8f, 1.2f);
                m.startSize = Range(0.12f, 0.24f);
                m.startColor = PortalCore;
                var em = ps.emission;
                em.rateOverTime = 34f;
                Circle(ps, 0.9f, 0.2f);
                var vel = ps.velocityOverLifetime;
                vel.enabled = true;
                vel.space = ParticleSystemSimulationSpace.World;
                vel.x = Range(0f, 0f);
                vel.z = Range(0f, 0f);
                vel.y = Range(1.6f, 3f);
                vel.orbitalY = new ParticleSystem.MinMaxCurve(3f);
                SizeOverLife(ps, 1f, 0f);
                ColorOverLife(ps, PortalCore, new Color(0.5f, 0.8f, 1f, 0f), 0.1f);
            });
            AlwaysSimulate(root);
            return root;
        }

        /// <summary>Точка прибытия: столб света и кольцо — видно издалека, противник знает, куда идёт подмога.</summary>
        private GameObject BuildTeleportDestination()
        {
            var root = Root("VFX_TeleportDestination", -1f);
            PS(root, "Beam", softAdd, ps =>
            {
                var m = ps.main;
                m.loop = true;
                m.simulationSpace = ParticleSystemSimulationSpace.Local;
                m.startLifetime = 0.6f;
                m.startSize3D = true;
                m.startSizeX = 2.4f;
                m.startSizeY = 14f;
                m.startSizeZ = 1f;
                m.startColor = new Color(0.6f, 0.85f, 1f, 0.75f);
                var em = ps.emission;
                em.rateOverTime = 9f;
                ps.transform.localPosition = Vector3.up * 7f;
                ps.GetComponent<ParticleSystemRenderer>().maxParticleSize = 4f;
                ColorOverLife(ps, new Color(0.7f, 0.9f, 1f, 0.8f), new Color(0.4f, 0.7f, 1f, 0.1f), 0.2f);
            }, ParticleSystemRenderMode.VerticalBillboard);
            PS(root, "Rise", softAdd, ps =>
            {
                var m = ps.main;
                m.loop = true;
                m.simulationSpace = ParticleSystemSimulationSpace.World;
                m.startLifetime = Range(0.9f, 1.4f);
                m.startSize = Range(0.18f, 0.32f);
                m.startColor = PortalCore;
                var em = ps.emission;
                em.rateOverTime = 40f;
                Circle(ps, 1.4f, 0.3f);
                var vel = ps.velocityOverLifetime;
                vel.enabled = true;
                vel.space = ParticleSystemSimulationSpace.World;
                vel.x = Range(0f, 0f);
                vel.z = Range(0f, 0f);
                vel.y = Range(2.5f, 5f);
                SizeOverLife(ps, 1f, 0f);
                ColorOverLife(ps, PortalCore, new Color(0.5f, 0.8f, 1f, 0f), 0.1f);
            });
            PS(root, "Ring", ringAdd, ps =>
            {
                var m = ps.main;
                m.loop = true;
                m.simulationSpace = ParticleSystemSimulationSpace.Local;
                m.startLifetime = 0.8f;
                m.startSize = 3.2f;
                m.startColor = Portal;
                var em = ps.emission;
                em.rateOverTime = 2.5f;
                var sol = ps.sizeOverLifetime;
                sol.enabled = true;
                sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 0.4f), new Keyframe(1f, 1.1f)));
                ColorOverLife(ps, Portal, new Color(0.5f, 0.75f, 1f, 0f), 0.1f);
            }, ParticleSystemRenderMode.HorizontalBillboard);
            AlwaysSimulate(root);
            return root;
        }

        private GameObject BuildTeleportArrive()
        {
            var root = Root("VFX_TeleportArrive", 1.4f);
            Flash(root, 4.5f, new Color(0.6f, 0.85f, 1f, 0.9f), 0.25f);
            GroundRing(root, 5.5f, new Color(0.6f, 0.86f, 1f, 0.95f), 0.45f);
            Sparks(root, 24, 4f, 9f, Portal, 0.5f, 0.2f);
            return root;
        }

        /// <summary>Метка над союзной башней при выборе точки телепорта.</summary>
        private GameObject BuildTeleportMarker()
        {
            var root = Root("VFX_TeleportMarker", -1f);
            PS(root, "Ring", ringAdd, ps =>
            {
                var m = ps.main;
                m.loop = true;
                m.simulationSpace = ParticleSystemSimulationSpace.Local;
                m.startLifetime = 1f;
                m.startSize = 5.5f;
                m.startColor = new Color(0.7f, 0.9f, 1f, 1f);
                var em = ps.emission;
                em.rateOverTime = 3f;
                var sol = ps.sizeOverLifetime;
                sol.enabled = true;
                sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1f), new Keyframe(1f, 0.7f)));
                ColorOverLife(ps, Portal, new Color(0.5f, 0.8f, 1f, 0f), 0.2f);
            }, ParticleSystemRenderMode.HorizontalBillboard);
            PS(root, "Glow", softAdd, ps =>
            {
                var m = ps.main;
                m.loop = true;
                m.simulationSpace = ParticleSystemSimulationSpace.Local;
                m.startLifetime = 0.9f;
                m.startSize = 4.8f;
                m.startColor = new Color(0.55f, 0.8f, 1f, 0.45f);
                var em = ps.emission;
                em.rateOverTime = 3f;
                ColorOverLife(ps, new Color(0.6f, 0.85f, 1f, 0.55f), new Color(0.5f, 0.8f, 1f, 0f), 0.3f);
            }, ParticleSystemRenderMode.HorizontalBillboard);
            // Столб над башней — метку видно, даже если кольцо у основания закрыто самой башней.
            PS(root, "Beacon", softAdd, ps =>
            {
                var m = ps.main;
                m.loop = true;
                m.simulationSpace = ParticleSystemSimulationSpace.Local;
                m.startLifetime = 0.7f;
                m.startSize3D = true;
                m.startSizeX = 1.6f;
                m.startSizeY = 16f;
                m.startSizeZ = 1f;
                m.startColor = new Color(0.6f, 0.86f, 1f, 0.55f);
                var em = ps.emission;
                em.rateOverTime = 5f;
                ps.transform.localPosition = Vector3.up * 8f;
                ps.GetComponent<ParticleSystemRenderer>().maxParticleSize = 4f;
                ColorOverLife(ps, new Color(0.65f, 0.88f, 1f, 0.6f), new Color(0.5f, 0.8f, 1f, 0.05f), 0.25f);
            }, ParticleSystemRenderMode.VerticalBillboard);
            AlwaysSimulate(root);
            return root;
        }

        // ---------- Погода: молнии ----------

        private static readonly Color Storm = new Color(0.72f, 0.85f, 1f);

        /// <summary>Метка молнии: пульсирующее кольцо на земле, диаметр 2 м при масштабе 1 (масштабируется радиусом).</summary>
        private GameObject BuildLightningMark()
        {
            var root = Root("VFX_LightningMark", -1f);
            PS(root, "Ring", ringAdd, ps =>
            {
                var m = ps.main;
                m.loop = true;
                m.simulationSpace = ParticleSystemSimulationSpace.Local;
                m.startLifetime = 0.45f;
                m.startSize = 2.1f;
                m.startColor = new Color(0.75f, 0.88f, 1f, 0.9f);
                var em = ps.emission;
                em.rateOverTime = 5f;
                var sol = ps.sizeOverLifetime;
                sol.enabled = true;
                sol.size = new ParticleSystem.MinMaxCurve(1f, new AnimationCurve(new Keyframe(0f, 1.1f), new Keyframe(1f, 0.85f)));
                ColorOverLife(ps, Storm, new Color(0.6f, 0.8f, 1f, 0f), 0.15f);
            }, ParticleSystemRenderMode.HorizontalBillboard);
            PS(root, "Glow", softAdd, ps =>
            {
                var m = ps.main;
                m.loop = true;
                m.simulationSpace = ParticleSystemSimulationSpace.Local;
                m.startLifetime = 0.6f;
                m.startSize = Range(1.4f, 2f);
                m.startColor = new Color(0.55f, 0.75f, 1f, 0.35f);
                var em = ps.emission;
                em.rateOverTime = 8f;
                ColorOverLife(ps, new Color(0.6f, 0.8f, 1f, 0.5f), new Color(0.5f, 0.7f, 1f, 0f), 0.2f);
            }, ParticleSystemRenderMode.HorizontalBillboard);
            PS(root, "Crackle", streakAdd, ps =>
            {
                var m = ps.main;
                m.loop = true;
                m.simulationSpace = ParticleSystemSimulationSpace.Local;
                m.startLifetime = Range(0.12f, 0.22f);
                m.startSpeed = Range(2f, 5f);
                m.startSize = Range(0.06f, 0.12f);
                m.startColor = new Color(0.85f, 0.95f, 1f);
                var em = ps.emission;
                em.rateOverTime = 26f;
                Circle(ps, 0.9f, 0.1f);
            }, ParticleSystemRenderMode.Stretch);
            // Метка — предупреждение игроку: симулируется всегда, даже вне кадра (иначе зацикленные частицы «засыпают»).
            foreach (ParticleSystem ps in root.GetComponentsInChildren<ParticleSystem>())
            {
                var main = ps.main;
                main.cullingMode = ParticleSystemCullingMode.AlwaysSimulate;
            }
            return root;
        }

        /// <summary>Удар молнии: двойная вспышка ломаного разряда с неба, кольцо по земле, искры.</summary>
        private GameObject BuildLightningStrike()
        {
            var root = Root("VFX_LightningStrike", 1.4f);
            Material bolt = U.Particle("M_FX_Bolt", U.FxTexture("fx_bolt.png"));
            bolt.SetColor("_BaseColor", new Color(2.2f, 2.5f, 3.2f, 1f)); // HDR — разряд подхватывает свечение (bloom)
            EditorUtility.SetDirty(bolt);
            PS(root, "Bolt", bolt, ps =>
            {
                var m = ps.main;
                m.simulationSpace = ParticleSystemSimulationSpace.Local;
                m.startLifetime = 0.22f;
                m.startSize3D = true;
                m.startSizeX = 3.2f;
                m.startSizeY = 26f;
                m.startSizeZ = 1f;
                m.startColor = new Color(0.9f, 0.96f, 1f, 1f);
                // Двойной разряд: второй через 0,09 с (Burst() перезаписывает список, поэтому оба сразу).
                ps.emission.SetBursts(new[] { new ParticleSystem.Burst(0f, (short)1), new ParticleSystem.Burst(0.09f, (short)1) });
                ps.transform.localPosition = Vector3.up * 11.5f; // нижний край чуть под землёй — разряд упирается в цель
                // Разряд выше половины экрана: без этого рендерер ужимает частицу к центру и она «висит» над целью.
                ps.GetComponent<ParticleSystemRenderer>().maxParticleSize = 4f;
                ColorOverLife(ps, new Color(1f, 1f, 1f, 1f), new Color(0.6f, 0.8f, 1f, 0f), 0.01f);
            }, ParticleSystemRenderMode.VerticalBillboard);
            Flash(root, 7f, new Color(0.75f, 0.88f, 1f, 0.95f), 0.22f);
            GroundRing(root, 6.5f, new Color(0.7f, 0.86f, 1f, 0.95f), 0.4f);
            Sparks(root, 30, 6f, 13f, Storm, 0.4f, 1f);
            DustPuff(root, 14, 1f, 4.5f, 1.3f, 0.8f);
            return root;
        }

        private GameObject BuildStun()
        {
            var root = Root("VFX_Stun", -1f);
            PS(root, "Stars", starAdd, ps =>
            {
                var m = ps.main;
                m.loop = true;
                m.duration = 1f;
                m.simulationSpace = ParticleSystemSimulationSpace.Local;
                m.startLifetime = 1.02f;
                m.startSize = 0.32f;
                m.startColor = new Color(1f, 0.88f, 0.55f, 1f);
                Burst(ps, 3);
                Circle(ps, 0.45f, 0f);
                var shape = ps.shape;
                shape.arcMode = ParticleSystemShapeMultiModeValue.BurstSpread;
                var vel = ps.velocityOverLifetime;
                vel.enabled = true;
                vel.space = ParticleSystemSimulationSpace.Local;
                vel.orbitalY = new ParticleSystem.MinMaxCurve(5f);
                vel.x = new ParticleSystem.MinMaxCurve(0f);
                vel.y = new ParticleSystem.MinMaxCurve(0f);
                vel.z = new ParticleSystem.MinMaxCurve(0f);
            });
            return root;
        }

        private GameObject BuildStructureDestroyed()
        {
            var root = Root("VFX_StructureDestroyed", 3.5f);
            Flash(root, 6f, new Color(1f, 0.8f, 0.5f, 0.8f), 0.3f);
            DustPuff(root, 34, 2f, 6f, 3.5f, 2.4f);
            Sparks(root, 30, 6f, 12f, Sun, 0.8f, 1.2f);
            if (rock != null && rockMat != null)
            {
                PS(root, "Debris", rockMat, ps =>
                {
                    var m = ps.main;
                    m.startLifetime = Range(0.9f, 1.4f);
                    m.startSpeed = Range(5f, 10f);
                    m.startSize = Range(0.25f, 0.6f);
                    m.startRotation3D = true;
                    m.startRotationX = Range(0f, Mathf.PI * 2f);
                    m.startRotationY = Range(0f, Mathf.PI * 2f);
                    m.startRotationZ = Range(0f, Mathf.PI * 2f);
                    m.gravityModifier = 2f;
                    Burst(ps, 16);
                    Cone(ps, 40f, 1.5f);
                    var rot = ps.rotationOverLifetime;
                    rot.enabled = true;
                    rot.z = Range(-6f, 6f);
                    var r = ps.GetComponent<ParticleSystemRenderer>();
                    r.mesh = rock;
                    r.shadowCastingMode = ShadowCastingMode.On;
                }, ParticleSystemRenderMode.Mesh);
            }
            return root;
        }

        private GameObject BuildUnitDeath()
        {
            var root = Root("VFX_UnitDeath", 1.6f);
            DustPuff(root, 8, 0.3f, 1.5f, 0.9f, 0.8f);
            PS(root, "Motes", softAdd, ps =>
            {
                var m = ps.main;
                m.startLifetime = Range(0.8f, 1.3f);
                m.startSpeed = Range(0.6f, 1.6f);
                m.startSize = Range(0.08f, 0.16f);
                m.startColor = Sun;
                Burst(ps, 12);
                Cone(ps, 25f, 0.4f);
                ColorOverLife(ps, SunHot, Sun, 0.1f);
            });
            return root;
        }

        /// <summary>Снаряд автоатаки: светящийся кристалл, шлейф и искры.</summary>
        private GameObject BuildOrb(string name, Color color, float size, float trailWidth, bool tower)
        {
            var root = Root(name, -1f);
            root.AddComponent<Projectile>();
            if (crystal != null)
            {
                var core = new GameObject("Core");
                core.transform.SetParent(root.transform, false);
                core.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
                core.transform.localScale = new Vector3(size, size * 1.8f, size);
                core.AddComponent<MeshFilter>().sharedMesh = crystal;
                var mr = core.AddComponent<MeshRenderer>();
                string matName = color == Sun ? "M_FX_Orb_Dawn" : "M_FX_Orb_Dusk";
                mr.sharedMaterial = U.Lit(matName, Color.Lerp(color, Color.white, 0.4f), 0.8f, 0f, color, 3f);
                mr.shadowCastingMode = ShadowCastingMode.Off;
            }
            PS(root, "Glow", softAdd, ps =>
            {
                var m = ps.main;
                m.loop = true;
                m.simulationSpace = ParticleSystemSimulationSpace.Local;
                m.startLifetime = 0.15f;
                m.startSize = size * 4.5f;
                m.startColor = color * new Color(1f, 1f, 1f, 0.6f);
                var em = ps.emission;
                em.rateOverTime = 30f;
            });
            if (tower)
            {
                PS(root, "Sparks", softAdd, ps =>
                {
                    var m = ps.main;
                    m.loop = true;
                    m.startLifetime = Range(0.2f, 0.4f);
                    m.startSize = Range(0.08f, 0.16f);
                    m.startColor = color;
                    var em = ps.emission;
                    em.rateOverTime = 40f;
                    Sphere(ps, 0.2f);
                });
            }
            var trail = root.AddComponent<TrailRenderer>();
            trail.sharedMaterial = trailAdd;
            trail.time = tower ? 0.28f : 0.18f;
            trail.widthCurve = new AnimationCurve(new Keyframe(0f, trailWidth), new Keyframe(1f, 0f));
            trail.colorGradient = Grad(Color.Lerp(color, Color.white, 0.3f), color * new Color(1f, 1f, 1f, 0f), 0.001f);
            trail.shadowCastingMode = ShadowCastingMode.Off;
            trail.minVertexDistance = 0.15f;
            return root;
        }

        private static void SetSpin(CrystalFloat spin, float speed, float bob)
        {
            var so = new SerializedObject(spin);
            so.FindProperty("spinSpeed").floatValue = speed;
            so.FindProperty("bobAmplitude").floatValue = bob;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        public GameObject ProjectileFor(TeamSide side, bool tower) =>
            tower ? (side == TeamSide.Dusk ? TowerProjectileDusk : TowerProjectileDawn)
                  : (side == TeamSide.Dusk ? CreepProjectileDusk : CreepProjectileDawn);
    }
}
