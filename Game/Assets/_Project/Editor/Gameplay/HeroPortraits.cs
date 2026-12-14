using System.Collections.Generic;
using System.IO;
using System.Linq;
using LastStand.EditorTools.MapGeneration;
using LastStand.EditorTools.ThirdParty;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.SceneManagement;

namespace LastStand.EditorTools.Gameplay
{
    /// <summary>
    /// Портреты героев для карточек выбора и HUD: рендер 3D-модели героя (KayKit) в позе покоя
    /// на фоне ар-деко — градиент и лучи в цвете стороны, золотая рамка. Так портрет совпадает с тем,
    /// как герой выглядит в игре. Готовые PNG лежат в Art/UI/Portraits и коммитятся;
    /// перерисовать — Last Stand ▸ Art ▸ Render Hero Portraits (нужна видеокарта, не -nographics).
    /// </summary>
    public static class HeroPortraits
    {
        public const string Dir = "Assets/_Project/Art/UI/Portraits";
        private const int Width = 512, Height = 640;

        private enum Side { Dawn, Dusk }

        private sealed class Spec
        {
            public string Key, Model, Texture;
            public string[] Keep = new string[0];
            public (string file, string slot)[] Attach = new (string, string)[0];
            public Side Side;
            public Color Rim;
            public float Yaw = -22f;
            public Color? Eyes;
            /// <summary>Свой материал героя (например, оттенок Cantor поверх общей модели), иначе общий M_KK_{Model}.</summary>
            public string Material;
            public Color Tint = Color.white;
            /// <summary>
            /// Версия портрета: если готовый PNG нарисован для другой версии (модель героя сменилась), он перерисовывается
            /// и без force. 0 — не проверяется.
            /// </summary>
            public int Revision;
        }

        private static readonly Color DawnRim = new Color(1f, 0.78f, 0.42f);
        private static readonly Color DuskRim = new Color(0.72f, 0.42f, 1f);

        /// <summary>Какая модель KayKit представляет каждого героя.</summary>
        private static readonly Spec[] Specs =
        {
            new Spec { Key = "aurel", Model = "Knight", Texture = "knight_texture.png", Keep = new[] { "1H_Sword", "Badge_Shield" }, Side = Side.Dawn, Rim = DawnRim },
            new Spec { Key = "vesper", Model = "RogueHooded", Texture = "rogue_texture.png", Keep = new[] { "Knife", "Knife_Offhand" }, Side = Side.Dusk, Rim = DuskRim, Yaw = 24f },
            // Bastion — модель Knight (как у Aurel), но с ростовым щитом, своим стальным оттенком (как в игре) и холодным контровым светом.
            new Spec
            {
                Key = "bastion", Model = "Knight", Texture = "knight_texture.png", Keep = new[] { "1H_Sword", "Rectangle_Shield" },
                Side = Side.Dawn, Rim = new Color(0.62f, 0.8f, 1f), Yaw = 26f, Material = "M_KK_Bastion", Tint = new Color(0.78f, 0.84f, 0.95f),
                Revision = 1
            },
            new Spec { Key = "lyra", Model = "Mage", Texture = "mage_texture.png", Keep = new[] { "1H_Wand", "Spellbook_open" }, Side = Side.Dawn, Rim = new Color(1f, 0.9f, 0.6f), Yaw = 20f },
            // Cantor — та же модель Barbarian, что у Bastion, но со своим оттенком (как в игре), зелёным контровым
            // светом «хора» и другим ракурсом, чтобы портреты не путались.
            new Spec
            {
                Key = "cantor", Model = "Barbarian", Texture = "barbarian_texture.png", Keep = new[] { "1H_Axe", "Barbarian_Round_Shield" },
                Side = Side.Dawn, Rim = new Color(0.5f, 1f, 0.66f), Yaw = 24f, Material = "M_KK_Cantor", Tint = new Color(0.82f, 0.95f, 0.86f)
            },
            // Ignara — модель Mage (как у Lyra), но со своим тёплым оттенком (как в игре) и огненным контровым светом.
            new Spec
            {
                Key = "ignara", Model = "Mage", Texture = "mage_texture.png", Keep = new[] { "1H_Wand", "Spellbook_open" },
                Side = Side.Dawn, Rim = new Color(1f, 0.48f, 0.18f), Yaw = -18f, Material = "M_KK_Ignara", Tint = new Color(1f, 0.84f, 0.74f)
            },
            new Spec
            {
                Key = "morrow", Model = "Skeleton_Rogue", Texture = "skeleton_texture.png",
                Attach = new[] { ("Skeleton_Blade", "handslot.r"), ("Skeleton_Blade", "handslot.l") },
                Side = Side.Dusk, Rim = DuskRim, Eyes = new Color(0.72f, 0.3f, 1f)
            },
            new Spec
            {
                Key = "kael", Model = "Skeleton_Mage", Texture = "skeleton_texture.png", Attach = new[] { ("Skeleton_Staff", "handslot.r") },
                Side = Side.Dusk, Rim = new Color(0.45f, 0.75f, 1f), Yaw = 22f, Eyes = new Color(0.45f, 0.8f, 1f)
            }
        };

        public static string PathFor(string key) => $"{Dir}/portrait_{key}.png";

        /// <summary>Вариант для панели героя в HUD: без своей рамки и виньетки — там уже есть рамка карточки.</summary>
        public static string HudPathFor(string key) => $"{Dir}/portrait_hud_{key}.png";

        public static Sprite Load(string key) => AssetDatabase.LoadAssetAtPath<Sprite>(PathFor(key));

        public static Sprite LoadHud(string key) => AssetDatabase.LoadAssetAtPath<Sprite>(HudPathFor(key));

        [MenuItem("Last Stand/Art/Render Hero Portraits", priority = 31)]
        public static void RenderMenu() => RenderAll(force: true);

        /// <summary>Рисует недостающие портреты (или все при force). Без видеокарты (batch -nographics) пропускает.</summary>
        public static void RenderAll(bool force)
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
            {
                if (Specs.Any(s => Load(s.Key) == null || LoadHud(s.Key) == null))
                    Debug.LogWarning("[Last Stand] Портреты героев не нарисованы: нет видеокарты (запуск без графики).");
                return;
            }
            if (!ThirdPartyArt.HasCharacters)
                return;

            MapAssetFactory.EnsureFolder(Dir);
            foreach (Spec spec in Specs)
            {
                if (!force && Load(spec.Key) != null && LoadHud(spec.Key) != null && IsCurrent(spec))
                    continue;
                if (AssetDatabase.LoadAssetAtPath<GameObject>($"{ThirdPartyArt.CharactersDir}/{spec.Model}.fbx") == null)
                {
                    Debug.LogWarning($"[Last Stand] Нет модели {spec.Model} для портрета {spec.Key}.");
                    continue;
                }
                Render(spec);
            }
        }

        // ---------- Рендер ----------

        private static void Render(Spec spec)
        {
            Scene scene = EditorSceneManager.NewPreviewScene();
            var temp = new List<Object>();
            try
            {
                GameObject Add(GameObject go)
                {
                    SceneManager.MoveGameObjectToScene(go, scene);
                    return go;
                }

                // Модель в позе покоя.
                var asset = AssetDatabase.LoadAssetAtPath<GameObject>($"{ThirdPartyArt.CharactersDir}/{spec.Model}.fbx");
                GameObject model = Add(Object.Instantiate(asset));
                model.transform.rotation = Quaternion.Euler(0f, 180f + spec.Yaw, 0f);
                foreach (string slotName in new[] { "handslot.r", "handslot.l" })
                {
                    Transform slot = ThirdPartyArt.FindDeep(model.transform, slotName);
                    if (slot == null) continue;
                    foreach (Transform prop in slot)
                        prop.gameObject.SetActive(spec.Keep.Contains(prop.name));
                }
                foreach (var (file, slotName) in spec.Attach)
                {
                    Transform slot = ThirdPartyArt.FindDeep(model.transform, slotName);
                    var weapon = AssetDatabase.LoadAssetAtPath<GameObject>($"{ThirdPartyArt.WeaponsDir}/{file}.fbx");
                    if (slot != null && weapon != null)
                        Object.Instantiate(weapon, slot, false);
                }
                Material body = ThirdPartyArt.TexturedMaterial(spec.Material ?? $"M_KK_{spec.Model}",
                    $"{ThirdPartyArt.CharactersDir}/{spec.Texture}", spec.Tint, 0.15f);
                Material eyes = spec.Eyes.HasValue
                    ? ThirdPartyArt.TexturedMaterial($"M_KK_{spec.Model}_Eyes", null, spec.Eyes.Value, 0.5f, emission: spec.Eyes.Value * 3f)
                    : body;
                ThirdPartyArt.RemapMaterials(model, n => n.StartsWith("Glow") ? eyes : body);
                AnimationClip idle = AssetDatabase.LoadAllAssetsAtPath($"{ThirdPartyArt.CharactersDir}/{spec.Model}.fbx")
                    .OfType<AnimationClip>().FirstOrDefault(c => c.name == "Idle");
                if (idle != null)
                    idle.SampleAnimation(model, idle.length * 0.35f);

                // Кадр: голова и плечи.
                Transform head = ThirdPartyArt.FindDeep(model.transform, "head");
                // Кость head — у основания огромной головы KayKit, поэтому центр кадра чуть выше неё.
                Vector3 target = (head != null ? head.position : model.transform.position + Vector3.up * 1.6f) + Vector3.up * 0.22f;
                const float fov = 24f, distance = 6.4f;
                Vector3 camPos = target + Vector3.back * distance + Vector3.up * 0.5f;

                var camGo = Add(new GameObject("Portrait Camera"));
                var cam = camGo.AddComponent<Camera>();
                cam.scene = scene;
                cam.fieldOfView = fov;
                cam.nearClipPlane = 0.1f;
                cam.farClipPlane = 50f;
                cam.clearFlags = CameraClearFlags.SolidColor;
                cam.backgroundColor = Color.black;
                cam.transform.position = camPos;
                cam.transform.LookAt(target);

                // Фон ар-деко — квад за героем во весь кадр.
                Texture2D bgTex = Background(spec);
                temp.Add(bgTex);
                var bgMat = new Material(Shader.Find("Universal Render Pipeline/Unlit"));
                bgMat.SetTexture("_BaseMap", bgTex);
                temp.Add(bgMat);
                GameObject quad = Add(GameObject.CreatePrimitive(PrimitiveType.Quad));
                Object.DestroyImmediate(quad.GetComponent<Collider>());
                quad.GetComponent<MeshRenderer>().sharedMaterial = bgMat;
                quad.GetComponent<MeshRenderer>().shadowCastingMode = ShadowCastingMode.Off;
                float bgDistance = distance + 4f;
                float h = 2f * bgDistance * Mathf.Tan(fov * 0.5f * Mathf.Deg2Rad) * 1.02f;
                quad.transform.position = cam.transform.position + cam.transform.forward * bgDistance;
                quad.transform.rotation = Quaternion.LookRotation(cam.transform.forward);
                quad.transform.localScale = new Vector3(h * Width / Height, h, 1f);

                // Свет: тёплый ключевой, холодная заливка, контровой в цвете стороны.
                Light Dir(string name, Color color, float intensity, Vector3 euler)
                {
                    var l = Add(new GameObject(name)).AddComponent<Light>();
                    l.type = LightType.Directional;
                    l.color = color;
                    l.intensity = intensity;
                    l.shadows = LightShadows.None;
                    l.transform.rotation = Quaternion.Euler(euler);
                    return l;
                }
                Dir("Key", new Color(1f, 0.93f, 0.82f), 1.35f, new Vector3(30f, 35f, 0f));
                Dir("Fill", new Color(0.6f, 0.68f, 1f), 0.45f, new Vector3(15f, -50f, 0f));
                Dir("Rim", spec.Rim, 2.6f, new Vector3(20f, 160f, 0f));

                var rt = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 8 };
                temp.Add(rt);
                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;
                var tex = new Texture2D(Width, Height, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, Width, Height), 0, 0);
                tex.Apply();
                RenderTexture.active = null;
                cam.targetTexture = null;
                File.WriteAllBytes(HudPathFor(spec.Key), tex.EncodeToPNG());
                FrameOverlay(tex, spec);
                File.WriteAllBytes(PathFor(spec.Key), tex.EncodeToPNG());
                temp.Add(tex);
            }
            finally
            {
                EditorSceneManager.ClosePreviewScene(scene);
                foreach (Object o in temp)
                    if (o != null) Object.DestroyImmediate(o);
            }

            foreach (string path in new[] { PathFor(spec.Key), HudPathFor(spec.Key) })
            {
                ImportSprite(path, 1024);
                if (spec.Revision > 0 && AssetImporter.GetAtPath(path) is AssetImporter imp && imp.userData != RevisionTag(spec))
                {
                    imp.userData = RevisionTag(spec);
                    imp.SaveAndReimport();
                }
            }
            Debug.Log($"[Last Stand] Портрет: {PathFor(spec.Key)} (+ HUD)");
        }

        private static string RevisionTag(Spec spec) => $"portrait-rev{spec.Revision}";

        /// <summary>Готовый портрет нарисован для текущей версии спецификации (см. <see cref="Spec.Revision"/>).</summary>
        private static bool IsCurrent(Spec spec)
        {
            if (spec.Revision <= 0)
                return true;
            AssetImporter imp = AssetImporter.GetAtPath(PathFor(spec.Key));
            return imp != null && imp.userData == RevisionTag(spec);
        }

        /// <summary>Импорт PNG как спрайта UI (портреты, иконки предметов).</summary>
        public static void ImportSprite(string path, int maxSize)
        {
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            if (imp.textureType == TextureImporterType.Sprite && imp.maxTextureSize == maxSize && !imp.mipmapEnabled)
                return;
            imp.textureType = TextureImporterType.Sprite;
            imp.spriteImportMode = SpriteImportMode.Single;
            imp.alphaIsTransparency = true;
            imp.mipmapEnabled = false;
            imp.maxTextureSize = maxSize;
            imp.SaveAndReimport();
        }

        // ---------- Фон и рамка ----------

        /// <summary>Градиент стороны, веер лучей и мягкое «солнце» за головой — как у исходного портрета Aurel.</summary>
        private static Texture2D Background(Spec spec)
        {
            bool dawn = spec.Side == Side.Dawn;
            Color top = dawn ? new Color(0.13f, 0.2f, 0.38f) : new Color(0.2f, 0.09f, 0.3f);
            Color bottom = dawn ? new Color(0.04f, 0.06f, 0.15f) : new Color(0.06f, 0.03f, 0.1f);
            Color ray = dawn ? new Color(1f, 0.82f, 0.48f) : new Color(0.78f, 0.5f, 1f);
            var tex = new Texture2D(Width, Height, TextureFormat.RGB24, false);
            var px = new Color[Width * Height];
            var center = new Vector2(Width * 0.5f, Height * 0.62f);
            for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                Color c = Color.Lerp(bottom, top, y / (float)Height);
                Vector2 d = new Vector2(x, y) - center;
                float angle = Mathf.Atan2(d.y, d.x);
                float r = d.magnitude;
                // 28 лучей: тонкие светлые полосы, затухающие к краям.
                float rays = Mathf.Pow(Mathf.Abs(Mathf.Cos(angle * 14f)), 40f);
                float fadeRays = Mathf.Clamp01(1f - r / (Height * 0.75f)) * Mathf.Clamp01((r - 60f) / 80f);
                c = Color.Lerp(c, ray, rays * fadeRays * 0.28f);
                // Солнце за головой.
                float glow = Mathf.Clamp01(1f - r / 230f);
                c = Color.Lerp(c, ray, glow * glow * 0.35f);
                px[y * Width + x] = c;
            }
            tex.SetPixels(px);
            tex.Apply();
            return tex;
        }

        /// <summary>Золотая рамка ар-деко поверх рендера: двойная линия и ромбы в серединах сторон.</summary>
        private static void FrameOverlay(Texture2D tex, Spec spec)
        {
            Color gold = new Color(0.91f, 0.77f, 0.5f);
            Color[] px = tex.GetPixels();
            void Put(int x, int y, float a)
            {
                if (x < 0 || y < 0 || x >= Width || y >= Height) return;
                int i = y * Width + x;
                px[i] = Color.Lerp(px[i], gold, a);
            }
            void RectLine(int inset, float alpha)
            {
                for (int x = inset; x < Width - inset; x++) { Put(x, inset, alpha); Put(x, Height - 1 - inset, alpha); }
                for (int y = inset; y < Height - inset; y++) { Put(inset, y, alpha); Put(Width - 1 - inset, y, alpha); }
            }
            RectLine(10, 0.95f);
            RectLine(11, 0.6f);
            RectLine(18, 0.45f);
            // Затемнение по краям (виньетка) — портрет «собирается» к центру.
            for (int y = 0; y < Height; y++)
            for (int x = 0; x < Width; x++)
            {
                float vx = Mathf.Abs(x / (float)Width - 0.5f) * 2f, vy = Mathf.Abs(y / (float)Height - 0.5f) * 2f;
                float v = Mathf.Clamp01(Mathf.Max(vx, vy) - 0.75f) * 1.4f;
                int i = y * Width + x;
                px[i] = Color.Lerp(px[i], Color.black, v * 0.45f);
            }
            // Ромбы в серединах сторон.
            foreach (Vector2Int c in new[] { new Vector2Int(Width / 2, 10), new Vector2Int(Width / 2, Height - 11), new Vector2Int(10, Height / 2), new Vector2Int(Width - 11, Height / 2) })
                for (int dy = -9; dy <= 9; dy++)
                for (int dx = -9; dx <= 9; dx++)
                    if (Mathf.Abs(dx) + Mathf.Abs(dy) <= 9)
                        Put(c.x + dx, c.y + dy, Mathf.Abs(dx) + Mathf.Abs(dy) >= 7 ? 1f : 0.85f);
            tex.SetPixels(px);
            tex.Apply();
        }
    }
}
