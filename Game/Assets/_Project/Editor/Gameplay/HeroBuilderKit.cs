using System;
using System.Collections.Generic;
using System.IO;
using LastStand.Core;
using LastStand.EditorTools.ThirdParty;
using LastStand.Heroes;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using U = LastStand.EditorTools.Gameplay.EditorAssetUtil;

namespace LastStand.EditorTools.Gameplay
{
    /// <summary>
    /// Общие шаги сборки героев (Vesper, Ignara): кольцо выделения, NavMeshAgent, перекрашенные копии общих
    /// эффектов, иконки-заглушки и место в списке героев.
    /// </summary>
    internal static class HeroBuilderKit
    {
        public const string IconsDir = ArtImportSettings.UiDir + "/Icons";

        public static GameObject ExistingVfx(string name) =>
            AssetDatabase.LoadAssetAtPath<GameObject>($"{U.VfxPrefabDir}/{name}.prefab");

        /// <summary>
        /// Копия общего эффекта в другом цвете (частицы, линии, свет, светящиеся меши). Яркость и прозрачность
        /// исходных цветов сохраняются, меняется оттенок. Пересоздаётся на месте (GUID сохраняется).
        /// </summary>
        public static GameObject Recolored(string source, string name, Color tint)
        {
            GameObject src = ExistingVfx(source);
            if (src == null)
            {
                Debug.LogError($"[Last Stand] Нет эффекта {source} в Prefabs/VFX — сначала выполните Build All.");
                return null;
            }
            var go = (GameObject)PrefabUtility.InstantiatePrefab(src);
            PrefabUtility.UnpackPrefabInstance(go, PrefabUnpackMode.Completely, InteractionMode.AutomatedAction);
            go.name = name;

            foreach (ParticleSystem ps in go.GetComponentsInChildren<ParticleSystem>(true))
            {
                ParticleSystem.MainModule main = ps.main;
                main.startColor = Tint(main.startColor, tint);
                ParticleSystem.ColorOverLifetimeModule col = ps.colorOverLifetime;
                if (col.enabled)
                    col.color = Tint(col.color, tint);
                ParticleSystem.TrailModule trails = ps.trails;
                if (trails.enabled)
                    trails.colorOverLifetime = Tint(trails.colorOverLifetime, tint);
            }
            foreach (TrailRenderer tr in go.GetComponentsInChildren<TrailRenderer>(true))
                tr.colorGradient = Tint(tr.colorGradient, tint);
            foreach (LineRenderer lr in go.GetComponentsInChildren<LineRenderer>(true))
                lr.colorGradient = Tint(lr.colorGradient, tint);
            foreach (Light l in go.GetComponentsInChildren<Light>(true))
                l.color = Tint(l.color, tint);
            int meshIndex = 0;
            foreach (MeshRenderer mr in go.GetComponentsInChildren<MeshRenderer>(true))
            {
                Material m = mr.sharedMaterial;
                if (m == null || m.shader == null || !m.shader.name.Contains("Lit"))
                    continue;
                mr.sharedMaterial = U.Lit($"M_FX_{name}_{meshIndex++}", Tint(Color.white, tint), 0.8f, 0f, tint, 3.5f);
            }
            return U.SavePrefab(go, U.VfxPrefabDir);
        }

        private static Color Tint(Color c, Color tint)
        {
            float v = Mathf.Max(c.r, Mathf.Max(c.g, c.b));
            return new Color(tint.r * v, tint.g * v, tint.b * v, c.a);
        }

        private static Gradient Tint(Gradient g, Color tint)
        {
            if (g == null)
                return null;
            GradientColorKey[] keys = g.colorKeys;
            for (int i = 0; i < keys.Length; i++)
                keys[i].color = Tint(keys[i].color, tint);
            var result = new Gradient { mode = g.mode };
            result.SetKeys(keys, g.alphaKeys);
            return result;
        }

        private static ParticleSystem.MinMaxGradient Tint(ParticleSystem.MinMaxGradient g, Color tint)
        {
            switch (g.mode)
            {
                case ParticleSystemGradientMode.Color:
                    return new ParticleSystem.MinMaxGradient(Tint(g.color, tint));
                case ParticleSystemGradientMode.TwoColors:
                    return new ParticleSystem.MinMaxGradient(Tint(g.colorMin, tint), Tint(g.colorMax, tint));
                case ParticleSystemGradientMode.Gradient:
                    return new ParticleSystem.MinMaxGradient(Tint(g.gradient, tint));
                case ParticleSystemGradientMode.TwoGradients:
                    return new ParticleSystem.MinMaxGradient(Tint(g.gradientMin, tint), Tint(g.gradientMax, tint));
                default:
                    return g;
            }
        }

        public static void AddSelectionRing(Transform parent, Mesh quad, float size)
        {
            var mat = AssetDatabase.LoadAssetAtPath<Material>($"{U.MaterialsDir}/M_Unit_SelectionRing.mat");
            var ring = new GameObject(UnitBounds.SelectionRingName);
            ring.transform.SetParent(parent, false);
            ring.transform.localPosition = Vector3.up * 0.06f;
            ring.transform.localScale = new Vector3(size, 1f, size);
            ring.AddComponent<MeshFilter>().sharedMesh = quad;
            var r = ring.AddComponent<MeshRenderer>();
            r.sharedMaterial = mat;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        public static NavMeshAgent AddAgent(GameObject root, float radius, float height, float speed, int priority)
        {
            var agent = root.AddComponent<NavMeshAgent>();
            agent.radius = radius;
            agent.height = height;
            agent.baseOffset = 0f;
            agent.speed = speed;
            agent.acceleration = 60f;
            agent.angularSpeed = 0f;
            agent.stoppingDistance = 0.1f;
            agent.autoBraking = true;
            agent.avoidancePriority = priority;
            agent.obstacleAvoidanceType = ObstacleAvoidanceType.HighQualityObstacleAvoidance;
            return agent;
        }

        /// <summary>
        /// Ставит героя на место заготовки с именем placeholder (заготовка удаляется). Если заготовки нет и герой уже
        /// в списке — ничего не меняет; если нет ни того, ни другого — вставляет героя на позицию fallbackSlot.
        /// </summary>
        public static void PlaceInRoster(HeroRoster roster, HeroDefinition def, string placeholder, int fallbackSlot)
        {
            var list = new List<HeroRoster.Entry>(roster.heroes ?? new HeroRoster.Entry[0]);
            int slot = -1;
            bool present = false;
            for (int i = 0; i < list.Count; i++)
            {
                HeroRoster.Entry e = list[i];
                if (e != null && e.hero == def) present = true;
                else if (slot < 0 && e != null && e.hero == null && e.name == placeholder) slot = i;
            }
            if (slot < 0 && present)
                return;

            int insertAt = slot >= 0 ? slot : Mathf.Min(fallbackSlot, list.Count);
            for (int i = list.Count - 1; i >= 0; i--)
            {
                HeroRoster.Entry e = list[i];
                bool remove = e == null || e.hero == def || (e.hero == null && e.name == placeholder);
                if (!remove) continue;
                list.RemoveAt(i);
                if (i < insertAt) insertAt--;
            }
            insertAt = Mathf.Clamp(insertAt, 0, list.Count);
            list.Insert(insertAt, new HeroRoster.Entry { hero = def });
            roster.heroes = list.ToArray();
            EditorUtility.SetDirty(roster);
        }

        /// <summary>Портреты героя (карточка и HUD); рисует недостающие. Возвращает (HUD, карточка).</summary>
        public static (Sprite hud, Sprite card) Portraits(string key, string heroName)
        {
            if (HeroPortraits.Load(key) == null || HeroPortraits.LoadHud(key) == null)
                HeroPortraits.RenderAll(false);
            Sprite card = HeroPortraits.Load(key);
            Sprite hud = HeroPortraits.LoadHud(key);
            if (card == null || hud == null)
                Debug.LogWarning($"[Last Stand] {heroName}: нет портретов Portraits/portrait_{key}*.png — запустите Render Hero Portraits.");
            return (hud != null ? hud : card, card);
        }

        /// <summary>
        /// Иконка-заглушка 128×128: диск в цвете способности и знак. Существующий файл не перезаписывается —
        /// художник может положить свою иконку под тем же именем.
        /// </summary>
        public static Sprite Icon(string name, Color color, Func<Vector2, bool> glyph)
        {
            U.EnsureFolder(IconsDir);
            string path = $"{IconsDir}/{name}.png";
            if (!File.Exists(path))
            {
                const int size = 128;
                var tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
                var pixels = new Color[size * size];
                Color dark = new Color(0.06f, 0.08f, 0.12f, 1f);
                for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    var p = new Vector2((x + 0.5f) / size * 2f - 1f, (y + 0.5f) / size * 2f - 1f);
                    float r = p.magnitude;
                    Color c = Color.Lerp(dark, color * 0.55f, Mathf.Clamp01(1f - r));
                    c.a = 1f;
                    if (Mathf.Abs(r - 0.9f) < 0.04f) c = color;
                    if (glyph(p)) c = Color.Lerp(color, Color.white, 0.35f);
                    pixels[y * size + x] = c;
                }
                tex.SetPixels(pixels);
                tex.Apply();
                File.WriteAllBytes(path, tex.EncodeToPNG());
                Object.DestroyImmediate(tex);
                AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            }
            return AssetDatabase.LoadAssetAtPath<Sprite>(path);
        }

        // ---------- Знаки иконок ----------

        /// <summary>Отрезок толщиной width.</summary>
        public static bool Segment(Vector2 p, Vector2 a, Vector2 b, float width)
        {
            Vector2 ab = b - a;
            float t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-6f));
            return (a + ab * t - p).magnitude < width;
        }

        public static bool Ring(Vector2 p, Vector2 c, float r, float width) => Mathf.Abs((p - c).magnitude - r) < width;

        public static bool Disc(Vector2 p, Vector2 c, float r) => (p - c).magnitude < r;
    }
}
