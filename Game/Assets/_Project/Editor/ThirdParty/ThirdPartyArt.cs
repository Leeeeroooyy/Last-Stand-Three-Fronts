using System.Collections.Generic;
using System.Linq;
using LastStand.EditorTools.MapGeneration;
using LastStand.Map;
using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using UnityEngine.Rendering;

namespace LastStand.EditorTools.ThirdParty
{
    /// <summary>
    /// Сторонние CC0-ассеты в Assets/ThirdParty: персонажи KayKit, природа Quaternius, башни Kenney.
    /// Настраивает импорт, создаёт материалы и аниматоры и собирает из моделей содержимое префабов.
    /// Если папки нет, генераторы карты и юнитов используют свои low-poly заглушки.
    /// </summary>
    public static class ThirdPartyArt
    {
        public const string Root = "Assets/ThirdParty";
        public const string KayKitDir = Root + "/KayKit";
        public const string CharactersDir = KayKitDir + "/Characters";
        public const string WeaponsDir = KayKitDir + "/Weapons";
        public const string NatureDir = Root + "/Quaternius/NatureMegaKit";
        public const string KenneyTowerDir = Root + "/Kenney/TowerDefenseKit/Models";
        public const string AudioDir = Root + "/Kenney/Audio";

        public const string GeneratedDir = MapAssetFactory.GeneratedDir + "/ThirdParty";
        public const string MaterialsDir = GeneratedDir + "/Materials";
        public const string AnimationDir = GeneratedDir + "/Animation";

        public static bool HasCharacters => Exists($"{CharactersDir}/Knight.fbx");
        public static bool HasNature => Exists($"{NatureDir}/Models/Pine_1.fbx");
        public static bool HasTowers => Exists($"{KenneyTowerDir}/tower-round-bottom-a.fbx");
        public static bool HasAudio => AssetDatabase.IsValidFolder(AudioDir);

        private static readonly Dictionary<string, Material> materialCache = new Dictionary<string, Material>();

        private static bool Exists(string path) => AssetDatabase.LoadAssetAtPath<Object>(path) != null;

        // ================= Импорт =================

        /// <summary>Клипы, которые должны зацикливаться (в FBX KayKit флаг цикла не выставлен).</summary>
        private static readonly HashSet<string> LoopClips = new HashSet<string>
        {
            "Idle", "Running_A", "Running_B", "Walking_A", "Jump_Idle", "2H_Melee_Idle", "Unarmed_Idle"
        };

        /// <summary>Настраивает импорт моделей и текстур. Вызывать до сборки префабов.</summary>
        public static void ConfigureImport()
        {
            materialCache.Clear();
            foreach (string guid in AssetDatabase.FindAssets("t:Model", new[] { Root }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var imp = (ModelImporter)AssetImporter.GetAtPath(path);
                bool character = path.StartsWith(CharactersDir);
                bool changed = false;

                if (imp.animationType != ModelImporterAnimationType.Generic && character)
                {
                    imp.animationType = ModelImporterAnimationType.Generic;
                    changed = true;
                }
                if (!character && (imp.importAnimation || imp.animationType != ModelImporterAnimationType.None))
                {
                    imp.importAnimation = false;
                    imp.animationType = ModelImporterAnimationType.None;
                    changed = true;
                }
                if (imp.importCameras || imp.importLights)
                {
                    imp.importCameras = false;
                    imp.importLights = false;
                    changed = true;
                }

                if (character && imp.importAnimation)
                {
                    ModelImporterClipAnimation[] clips = imp.clipAnimations.Length > 0 ? imp.clipAnimations : imp.defaultClipAnimations;
                    bool loopChanged = false;
                    foreach (var c in clips)
                    {
                        bool loop = LoopClips.Contains(c.name);
                        if (c.loopTime != loop)
                        {
                            c.loopTime = loop;
                            loopChanged = true;
                        }
                    }
                    if (loopChanged || imp.clipAnimations.Length == 0)
                    {
                        imp.clipAnimations = clips;
                        changed = true;
                    }
                }

                if (changed)
                    imp.SaveAndReimport();
            }

            foreach (string guid in AssetDatabase.FindAssets("t:Texture2D", new[] { Root }))
            {
                string path = AssetDatabase.GUIDToAssetPath(guid);
                var imp = (TextureImporter)AssetImporter.GetAtPath(path);
                bool palette = path.Contains("/Kenney/");
                const int maxSize = 512;
                FilterMode filter = palette ? FilterMode.Point : FilterMode.Bilinear;
                if (imp.maxTextureSize == maxSize && imp.filterMode == filter && imp.mipmapEnabled == !palette)
                    continue;
                imp.maxTextureSize = maxSize;
                imp.filterMode = filter;
                imp.mipmapEnabled = !palette;
                imp.alphaIsTransparency = path.Contains("Lea");
                imp.SaveAndReimport();
            }
        }

        // ================= Материалы =================

        public static Material TexturedMaterial(string name, string texturePath, Color tint, float smoothness = 0.1f,
            bool alphaClip = false, bool doubleSided = false, Color? emission = null)
        {
            if (materialCache.TryGetValue(name, out Material cached) && cached != null)
                return cached;

            MapAssetFactory.EnsureFolder(MaterialsDir);
            var m = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = name, enableInstancing = true };
            var tex = texturePath != null ? AssetDatabase.LoadAssetAtPath<Texture2D>(texturePath) : null;
            if (tex != null)
            {
                m.SetTexture("_BaseMap", tex);
                m.SetTexture("_MainTex", tex);
            }
            m.SetColor("_BaseColor", tint);
            m.SetFloat("_Smoothness", smoothness);
            m.SetFloat("_Metallic", 0f);
            if (alphaClip)
            {
                m.SetFloat("_AlphaClip", 1f);
                m.SetFloat("_Cutoff", 0.45f);
                m.EnableKeyword("_ALPHATEST_ON");
                m.renderQueue = (int)RenderQueue.AlphaTest;
                m.SetOverrideTag("RenderType", "TransparentCutout");
            }
            if (doubleSided)
            {
                m.SetFloat("_Cull", (float)CullMode.Off);
                m.doubleSidedGI = true;
            }
            if (emission.HasValue)
            {
                m.EnableKeyword("_EMISSION");
                m.SetColor("_EmissionColor", emission.Value);
                m.globalIlluminationFlags = MaterialGlobalIlluminationFlags.RealtimeEmissive;
            }
            m = MapAssetFactory.SaveOrReplace(m, $"{MaterialsDir}/{name}.mat");
            materialCache[name] = m;
            return m;
        }

        /// <summary>Заменяет материалы модели по имени исходного материала из FBX.</summary>
        public static void RemapMaterials(GameObject model, System.Func<string, Material> map)
        {
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
            {
                Material[] mats = r.sharedMaterials;
                for (int i = 0; i < mats.Length; i++)
                {
                    Material replacement = map(mats[i] != null ? mats[i].name : string.Empty);
                    if (replacement != null)
                        mats[i] = replacement;
                }
                r.sharedMaterials = mats;
            }
        }

        // ================= Модели =================

        /// <summary>Вставляет FBX как вложенный префаб (сохраняет оси и масштаб модели).</summary>
        public static GameObject AddModel(Transform parent, string assetPath, string name, Vector3 localPosition, float scale,
            float yaw = 0f)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(assetPath);
            if (asset == null)
                throw new System.IO.FileNotFoundException($"[Last Stand] Нет модели {assetPath}");
            var go = (GameObject)PrefabUtility.InstantiatePrefab(asset, parent);
            go.name = name;
            go.transform.localPosition = localPosition;
            go.transform.localRotation = Quaternion.Euler(0f, yaw, 0f);
            go.transform.localScale = Vector3.one * scale;
            return go;
        }

        public static Transform FindDeep(Transform root, string name)
        {
            if (root.name == name)
                return root;
            foreach (Transform child in root)
            {
                Transform found = FindDeep(child, name);
                if (found != null)
                    return found;
            }
            return null;
        }

        public static void SetStaticRecursive(GameObject go, StaticEditorFlags flags)
        {
            foreach (Transform t in go.GetComponentsInChildren<Transform>(true))
                GameObjectUtility.SetStaticEditorFlags(t.gameObject, flags);
        }

        // ================= Персонажи KayKit =================

        /// <summary>Описание персонажа: модель, оставляемое оружие, клипы и момент удара в клипе атаки.</summary>
        public sealed class CharacterSpec
        {
            public string Model;
            /// <summary>
            /// Своё имя аниматора и материала (AC_{Name}, M_KK_{Name}), если модель уже занята другим юнитом
            /// со своим набором клипов. Пусто — AC_{Model} и M_KK_{Model}.
            /// </summary>
            public string Name;
            public string Texture;
            /// <summary>Оттенок текстуры тела (только вместе со своим Name, чтобы не перекрасить общий материал).</summary>
            public Color Tint = Color.white;
            public float Scale = 1f;
            /// <summary>Объекты-реквизит в руках, которые оставляем (остальной реквизит из FBX скрывается).</summary>
            public string[] KeepProps = new string[0];
            /// <summary>Оружие из отдельных FBX: (файл, имя слота handslot.r / handslot.l).</summary>
            public (string file, string slot)[] Attach = new (string, string)[0];
            public string[] Idle = { "Idle" };
            public string[] Run = { "Running_A" };
            public string[] Attack = { "1H_Melee_Attack_Chop" };
            public string[] Cast = { "Spellcast_Shoot", "Spellcasting" };
            public string[] Death = { "Death_A" };
            public string[] Air = { "Jump_Idle" };
            public string[] Land = { "Jump_Land" };
            /// <summary>
            /// Отдельные анимации способностей: имя состояния (его указывает AbilityDefinition.castAnimation),
            /// клипы-кандидаты и кость, по пику скорости которой ищется момент «срабатывания».
            /// Пустая кость — срабатывание в конце клипа (например, отрыв от земли в прыжке).
            /// </summary>
            public (string state, string[] clips, string bone)[] Skills = new (string, string[], string)[0];
            public string AttackBone = "hand.r";
            /// <summary>Секунда клипа атаки, когда оружие попадает (для синхронизации с замахом). Уточняется замером.</summary>
            public float AttackImpact = 0.45f;
            public float CastImpact = 0.35f;
            /// <summary>Замеренные моменты срабатывания для Skills (заполняет BuildController).</summary>
            public float[] SkillImpacts = new float[0];
            /// <summary>Скорость бега, при которой ноги клипа не скользят, м/с.</summary>
            public float RunSpeed = 5.5f;
            public Color? EyeGlow;

            /// <summary>Имя для аниматора и материала: Name или Model.</summary>
            public string Id => string.IsNullOrEmpty(Name) ? Model : Name;
        }

        /// <summary>Реквизит в руках персонажей KayKit (всё, что прикреплено к handslot).</summary>
        private static readonly string[] HandslotNames = { "handslot.r", "handslot.l" };

        public static GameObject BuildCharacterModel(Transform parent, CharacterSpec spec, out Animator animator)
        {
            GameObject model = AddModel(parent, $"{CharactersDir}/{spec.Model}.fbx", "Model", Vector3.zero, spec.Scale);

            // Реквизит: прячем лишнее оружие, щиты и кружки.
            foreach (string slotName in HandslotNames)
            {
                Transform slot = FindDeep(model.transform, slotName);
                if (slot == null) continue;
                foreach (Transform prop in slot)
                    prop.gameObject.SetActive(spec.KeepProps.Contains(prop.name));
            }
            foreach (var (file, slotName) in spec.Attach)
            {
                Transform slot = FindDeep(model.transform, slotName);
                if (slot != null)
                    AddModel(slot, $"{WeaponsDir}/{file}.fbx", file, Vector3.zero, 1f);
            }

            Material body = TexturedMaterial($"M_KK_{spec.Id}", $"{CharactersDir}/{spec.Texture}",
                string.IsNullOrEmpty(spec.Name) ? Color.white : spec.Tint, 0.15f);
            Material eyes = spec.EyeGlow.HasValue
                ? TexturedMaterial($"M_KK_{spec.Model}_Eyes", null, spec.EyeGlow.Value, 0.5f, emission: spec.EyeGlow.Value * 3f)
                : body;
            RemapMaterials(model, n => n.StartsWith("Glow") ? eyes : body);
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
                r.shadowCastingMode = ShadowCastingMode.On;

            animator = model.GetComponent<Animator>();
            if (animator == null)
                animator = model.AddComponent<Animator>();
            animator.runtimeAnimatorController = BuildController(spec);
            animator.applyRootMotion = false;
            animator.cullingMode = AnimatorCullingMode.CullUpdateTransforms;
            return model;
        }

        /// <summary>Аниматор юнита: Idle ↔ Run по скорости, Attack/Cast по триггеру, Air, Death.</summary>
        public static AnimatorController BuildController(CharacterSpec spec)
        {
            MapAssetFactory.EnsureFolder(AnimationDir);
            string path = $"{AnimationDir}/AC_{spec.Id}.controller";
            AssetDatabase.DeleteAsset(path);
            var ac = AnimatorController.CreateAnimatorControllerAtPath(path);

            string fbx = $"{CharactersDir}/{spec.Model}.fbx";
            AnimationClip[] clips = AssetDatabase.LoadAllAssetsAtPath(fbx).OfType<AnimationClip>()
                .Where(c => !c.name.StartsWith("__preview")).ToArray();
            AnimationClip Clip(string[] names)
            {
                foreach (string n in names)
                {
                    AnimationClip c = clips.FirstOrDefault(x => x.name == n);
                    if (c != null) return c;
                }
                Debug.LogWarning($"[Last Stand] В {spec.Model} нет клипа {string.Join("/", names)}");
                return clips.FirstOrDefault(x => x.name == "Idle");
            }

            ac.AddParameter("Speed", AnimatorControllerParameterType.Float);
            ac.AddParameter(new AnimatorControllerParameter { name = "RunSpeed", type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
            ac.AddParameter(new AnimatorControllerParameter { name = "AttackSpeed", type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
            ac.AddParameter(new AnimatorControllerParameter { name = "CastSpeed", type = AnimatorControllerParameterType.Float, defaultFloat = 1f });
            ac.AddParameter("Attack", AnimatorControllerParameterType.Trigger);
            ac.AddParameter("Cast", AnimatorControllerParameterType.Trigger);
            ac.AddParameter("Dead", AnimatorControllerParameterType.Bool);
            ac.AddParameter("Air", AnimatorControllerParameterType.Bool);

            AnimatorStateMachine sm = ac.layers[0].stateMachine;
            AnimatorState idle = sm.AddState("Idle", new Vector3(300, 0));
            idle.motion = Clip(spec.Idle);
            AnimatorState run = sm.AddState("Run", new Vector3(300, 120));
            run.motion = Clip(spec.Run);
            run.speedParameterActive = true;
            run.speedParameter = "RunSpeed";
            AnimatorState attack = sm.AddState("Attack", new Vector3(600, 0));
            attack.motion = Clip(spec.Attack);
            attack.speedParameterActive = true;
            attack.speedParameter = "AttackSpeed";
            AnimatorState cast = sm.AddState("Cast", new Vector3(600, 120));
            cast.motion = Clip(spec.Cast);
            cast.speedParameterActive = true;
            cast.speedParameter = "CastSpeed";
            AnimatorState air = sm.AddState("Air", new Vector3(600, 240));
            air.motion = Clip(spec.Air);
            AnimatorState death = sm.AddState("Death", new Vector3(0, 240));
            death.motion = Clip(spec.Death);
            AnimatorState land = sm.AddState("Land", new Vector3(900, 240));
            land.motion = Clip(spec.Land);
            sm.defaultState = idle;

            // Момент удара в клипе атаки — по пику скорости руки с оружием.
            AnimationClip attackClip = (AnimationClip)attack.motion;
            spec.AttackImpact = MeasureImpact(fbx, attackClip, spec.AttackBone, spec.AttackImpact);
            spec.CastImpact = MeasureImpact(fbx, (AnimationClip)cast.motion, "hand.r", spec.CastImpact);

            // Состояния способностей: запускаются кодом по имени (CrossFade), скорость — CastSpeed.
            var oneShots = new List<AnimatorState> { attack, cast };
            spec.SkillImpacts = new float[spec.Skills.Length];
            for (int i = 0; i < spec.Skills.Length; i++)
            {
                var (stateName, clipNames, bone) = spec.Skills[i];
                AnimatorState skill = sm.AddState(stateName, new Vector3(900, i * 80 - 80));
                AnimationClip clip = Clip(clipNames);
                skill.motion = clip;
                skill.speedParameterActive = true;
                skill.speedParameter = "CastSpeed";
                spec.SkillImpacts[i] = string.IsNullOrEmpty(bone) ? clip.length * 0.95f : MeasureImpact(fbx, clip, bone, clip.length * 0.4f);
                oneShots.Add(skill);
            }

            AnimatorStateTransition T(AnimatorState from, AnimatorState to, float duration)
            {
                var t = from.AddTransition(to);
                t.hasExitTime = false;
                t.duration = duration;
                return t;
            }
            AnimatorStateTransition Any(AnimatorState to, float duration, bool toSelf)
            {
                var t = sm.AddAnyStateTransition(to);
                t.hasExitTime = false;
                t.duration = duration;
                t.canTransitionToSelf = toSelf;
                return t;
            }

            T(idle, run, 0.12f).AddCondition(AnimatorConditionMode.Greater, 0.25f, "Speed");
            T(run, idle, 0.15f).AddCondition(AnimatorConditionMode.Less, 0.25f, "Speed");

            var toAttack = Any(attack, 0.06f, true);
            toAttack.AddCondition(AnimatorConditionMode.If, 0, "Attack");
            toAttack.AddCondition(AnimatorConditionMode.IfNot, 0, "Dead");
            var toCast = Any(cast, 0.06f, true);
            toCast.AddCondition(AnimatorConditionMode.If, 0, "Cast");
            toCast.AddCondition(AnimatorConditionMode.IfNot, 0, "Dead");
            var toAir = Any(air, 0.1f, false);
            toAir.AddCondition(AnimatorConditionMode.If, 0, "Air");
            toAir.AddCondition(AnimatorConditionMode.IfNot, 0, "Dead");
            Any(death, 0.1f, false).AddCondition(AnimatorConditionMode.If, 0, "Dead");

            foreach (AnimatorState oneShot in oneShots)
            {
                // Если герой уже бежит — уходим в бег, не доигрывая хвост клипа.
                var toRun = oneShot.AddTransition(run);
                toRun.hasExitTime = true;
                toRun.exitTime = 0.5f;
                toRun.duration = 0.15f;
                toRun.AddCondition(AnimatorConditionMode.Greater, 0.25f, "Speed");
                var back = oneShot.AddTransition(idle);
                back.hasExitTime = true;
                back.exitTime = 0.92f;
                back.duration = 0.12f;
            }
            T(air, land, 0.05f).AddCondition(AnimatorConditionMode.IfNot, 0, "Air");
            var landed = land.AddTransition(idle);
            landed.hasExitTime = true;
            landed.exitTime = 0.7f;
            landed.duration = 0.15f;
            var landRun = land.AddTransition(run);
            landRun.hasExitTime = true;
            landRun.exitTime = 0.3f;
            landRun.duration = 0.12f;
            landRun.AddCondition(AnimatorConditionMode.Greater, 0.25f, "Speed");
            T(death, idle, 0f).AddCondition(AnimatorConditionMode.IfNot, 0, "Dead");

            EditorUtility.SetDirty(ac);
            return ac;
        }

        /// <summary>
        /// Момент «удара» в клипе — кадр, где кость (кисть) движется быстрее всего в средней части клипа.
        /// Так замах, бросок или взмах рукой совпадают с моментом, когда способность реально срабатывает.
        /// </summary>
        public static float MeasureImpact(string fbxPath, AnimationClip clip, string boneName, float fallback)
        {
            var asset = AssetDatabase.LoadAssetAtPath<GameObject>(fbxPath);
            if (asset == null || clip == null)
                return fallback;
            GameObject go = Object.Instantiate(asset);
            try
            {
                Transform bone = FindDeep(go.transform, boneName);
                if (bone == null)
                    return fallback;
                const float step = 1f / 60f;
                float best = -1f, bestTime = fallback;
                clip.SampleAnimation(go, 0f);
                Vector3 prev = bone.position;
                for (float t = step; t <= clip.length; t += step)
                {
                    clip.SampleAnimation(go, t);
                    Vector3 p = bone.position;
                    float speed = (p - prev).magnitude / step;
                    prev = p;
                    if (t < clip.length * 0.12f || t > clip.length * 0.8f)
                        continue;
                    if (speed > best)
                    {
                        best = speed;
                        bestTime = t;
                    }
                }
                return best > 0.05f ? bestTime : fallback;
            }
            finally
            {
                Object.DestroyImmediate(go);
            }
        }

        // ================= Природа Quaternius =================

        /// <summary>Модели деревьев: первые четыре — прежние варианты (имена префабов не меняются), дальше — добавленные.</summary>
        private static readonly string[] TreeModels =
        {
            "Pine_1", "Pine_3", "Pine_5", "CommonTree_1",
            "Pine_2", "Pine_4", "CommonTree_2", "CommonTree_4"
        };

        /// <summary>Сколько вариантов деревьев умеет собирать BuildTree.</summary>
        public static int TreeModelCount => TreeModels.Length;

        /// <summary>Имя FBX-модели дерева (без расширения) для варианта index.</summary>
        public static string TreeModelName(int index) => TreeModels[index];

        /// <summary>Есть ли FBX дерева варианта index в проекте.</summary>
        public static bool HasTreeModel(int index) =>
            index >= 0 && index < TreeModels.Length && Exists($"{NatureDir}/Models/{TreeModels[index]}.fbx");

        /// <summary>Есть ли модель куста для подлеска.</summary>
        public static bool HasBush => Exists($"{NatureDir}/Models/Bush_Common.fbx");

        /// <summary>Листва Dawn — живая зелень, Dusk — холодные сине-фиолетовые тона.</summary>
        private static Color LeafTint(TeamSide side, bool alt) => side == TeamSide.Dusk
            ? (alt ? new Color(0.42f, 0.3f, 0.5f) : new Color(0.22f, 0.4f, 0.42f))
            : (alt ? new Color(0.52f, 0.66f, 0.27f) : new Color(0.3f, 0.52f, 0.26f));

        /// <summary>
        /// Содержимое префаба дерева (index 0–3 — те же варианты, что у заглушек Tree_Pine_A/B/C и Tree_Round_A,
        /// 4–7 — дополнительные модели). Нечётные варианты получают альтернативный оттенок листвы.
        /// </summary>
        public static void BuildTree(GameObject root, int index, TeamSide side)
        {
            bool alt = (index & 1) == 1;
            string model = TreeModels[index];
            bool pine = model.StartsWith("Pine");
            Material bark = TexturedMaterial("M_QN_Bark", $"{NatureDir}/Textures/Bark_NormalTree.png", new Color(0.85f, 0.8f, 0.75f), 0.05f);
            Material leaves = TexturedMaterial($"M_QN_{(pine ? "Pine" : "Leaves")}_{side}{(alt ? "Alt" : "")}",
                $"{NatureDir}/Textures/{(pine ? "Leaf_Pine" : "Leaves_NormalTree")}.png", LeafTint(side, alt), 0.05f, alphaClip: true, doubleSided: true);

            GameObject mesh = AddModel(root.transform, $"{NatureDir}/Models/{model}.fbx", "Mesh", Vector3.zero, pine ? 0.78f : 0.82f);
            RemapMaterials(mesh, n => n.StartsWith("Bark") ? bark : leaves);
            SetStaticRecursive(mesh, StaticEditorFlags.BatchingStatic);
        }

        /// <summary>
        /// Содержимое префаба куста подлеска: без коллайдера и без теней (чистая декорация, не влияет на NavMesh).
        /// </summary>
        public static void BuildBush(GameObject root, TeamSide side)
        {
            Material leaves = TexturedMaterial($"M_QN_Bush_{side}", $"{NatureDir}/Textures/Leaves_TwistedTree.png",
                LeafTint(side, true), 0.05f, alphaClip: true, doubleSided: true);
            GameObject mesh = AddModel(root.transform, $"{NatureDir}/Models/Bush_Common.fbx", "Mesh", Vector3.zero, 0.8f);
            RemapMaterials(mesh, _ => leaves);
            foreach (Renderer r in mesh.GetComponentsInChildren<Renderer>(true))
                r.shadowCastingMode = ShadowCastingMode.Off;
            SetStaticRecursive(mesh, StaticEditorFlags.BatchingStatic);
        }

        public static void BuildRock(GameObject root, int index)
        {
            Material rock = TexturedMaterial("M_QN_Rock", $"{NatureDir}/Textures/Rocks_Diffuse.png", new Color(0.82f, 0.8f, 0.78f), 0.08f);
            GameObject mesh = AddModel(root.transform, $"{NatureDir}/Models/Rock_Medium_{index + 1}.fbx", "Mesh", new Vector3(0f, -0.1f, 0f), 0.55f);
            RemapMaterials(mesh, _ => rock);
            SetStaticRecursive(mesh, StaticEditorFlags.BatchingStatic);
        }

        // ================= Башни Kenney =================

        /// <summary>Модульная башня Kenney (основание, два яруса, зубцы). Возвращает высоту верха, м.</summary>
        public static float BuildTowerBody(GameObject root, TeamSide side)
        {
            const float scale = 3.4f;
            string v = side == TeamSide.Dawn ? "a" : "b";
            Color tint = side == TeamSide.Dawn ? new Color(1f, 0.97f, 0.92f) : new Color(0.7f, 0.62f, 0.78f);
            Color accent = side == TeamSide.Dawn ? new Color(0.9f, 0.68f, 0.26f) : new Color(0.52f, 0.2f, 0.62f);
            string palette = FactionPalette($"{KenneyTowerDir}/Textures/colormap.png", side, accent);
            Material mat = TexturedMaterial($"M_KN_Tower_{side}", palette, tint, 0.15f);

            var body = new GameObject("Body");
            body.transform.SetParent(root.transform, false);
            float y = 0f;
            foreach (var (piece, height) in new[]
                     {
                         ("tower-round-base", 0.21f), ($"tower-round-bottom-{v}", 0.6f), ($"tower-round-middle-{v}", 0.6f),
                         ($"tower-round-middle-{(v == "a" ? "b" : "a")}", 0.6f), ($"tower-round-top-{v}", 0.5f)
                     })
            {
                GameObject part = AddModel(body.transform, $"{KenneyTowerDir}/{piece}.fbx", piece, new Vector3(0f, y, 0f), scale);
                RemapMaterials(part, _ => mat);
                y += height * scale;
            }
            return y;
        }

        /// <summary>
        /// Копия палитры Kenney, где красные тона заменены цветом стороны (золото Dawn, фиолет Dusk),
        /// с сохранением яркости — так отделка башен совпадает с остальной базой.
        /// </summary>
        private static string FactionPalette(string sourcePath, TeamSide side, Color accent)
        {
            string path = $"{GeneratedDir}/T_KN_colormap_{side}.png";
            var src = new Texture2D(2, 2, TextureFormat.RGBA32, false);
            src.LoadImage(System.IO.File.ReadAllBytes(sourcePath));
            Color32[] px = src.GetPixels32();
            Color.RGBToHSV(accent, out float ah, out float asat, out _);
            for (int i = 0; i < px.Length; i++)
            {
                Color c = px[i];
                Color.RGBToHSV(c, out float h, out float s, out float val);
                bool red = (h < 0.05f || h > 0.94f) && s > 0.35f;
                if (red)
                {
                    Color n = Color.HSVToRGB(ah, Mathf.Lerp(s, asat, 0.7f), Mathf.Min(1f, val * 1.05f));
                    px[i] = new Color(n.r, n.g, n.b, c.a);
                }
            }
            src.SetPixels32(px);
            MapAssetFactory.EnsureFolder(GeneratedDir);
            System.IO.File.WriteAllBytes(path, src.EncodeToPNG());
            Object.DestroyImmediate(src);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            var imp = (TextureImporter)AssetImporter.GetAtPath(path);
            imp.filterMode = FilterMode.Point;
            imp.mipmapEnabled = false;
            imp.SaveAndReimport();
            return path;
        }
    }
}
