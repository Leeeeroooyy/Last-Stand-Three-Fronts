using System;
using System.IO;
using LastStand.Abilities;
using LastStand.Core;
using LastStand.EditorTools.ThirdParty;
using LastStand.Heroes;
using LastStand.Units;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;
using U = LastStand.EditorTools.Gameplay.EditorAssetUtil;

namespace LastStand.EditorTools.Gameplay
{
    /// <summary>
    /// Last Stand ▸ Gameplay ▸ Build Hero Cantor — создаёт или обновляет на месте только ассеты героя Cantor:
    /// эффекты-заглушки, четыре способности, префаб (модель KayKit Barbarian с отдельным материалом-оттенком
    /// и готовым аниматором AC_Barbarian), HeroDefinition, иконки-заглушки, и добавляет героя в HeroRoster.
    /// MatchConfig, Aurel и остальные данные не трогает. Повторный запуск безопасен (GUID сохраняются).
    /// Нужен уже выполненный Build All (общие эффекты, материалы, AC_Barbarian). После нового Build All
    /// запустить этот пункт снова: Build All пересоздаёт AC_Barbarian и перезаписывает список героев.
    /// </summary>
    public static class CantorBuilder
    {
        public const string HeroPath = U.DataDir + "/Hero_Cantor.asset";
        private const string IconsDir = ArtImportSettings.UiDir + "/Icons";
        private const string ModelName = "Barbarian";
        private const string ControllerPath = ThirdPartyArt.AnimationDir + "/AC_Barbarian.controller";
        private const float ModelScale = 1f;
        private const float RunAnimSpeed = 6f;
        /// <summary>Заготовка, место которой занимает Cantor в списке героев.</summary>
        private const string ReplacedPlaceholder = "Lyra";
        /// <summary>Позиция Cantor в списке, если заготовки уже нет (её прежнее место: Aurel, Vesper, Bastion, Cantor…).</summary>
        private const int RosterSlot = 3;

        // Цвета стоек A, B, C (те же — в HeroStance на префабе).
        private static readonly Color AttackColor = new Color(1f, 0.45f, 0.25f);
        private static readonly Color DefenseColor = new Color(0.4f, 0.95f, 0.5f);
        private static readonly Color TempoColor = new Color(0.35f, 0.8f, 1f);
        private static readonly Color AnthemColor = new Color(1f, 0.82f, 0.45f);
        private static readonly Color BodyTint = new Color(0.82f, 0.95f, 0.86f);

        private sealed class Vfx
        {
            public GameObject HitSpark, LeapLand, Stun, UnitDeath, LeapTakeoff;
            public GameObject Frog, Ring, Hymn, Wave;
        }

        [MenuItem("Last Stand/Gameplay/Build Hero Cantor", priority = 12)]
        public static void BuildMenu()
        {
            if (!UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            Build();
        }

        /// <summary>Создать/обновить ассеты Cantor. false — не хватает исходных ассетов (см. консоль).</summary>
        public static bool Build()
        {
            if (!ThirdPartyArt.HasCharacters)
            {
                Debug.LogError("[Last Stand] Cantor: нет персонажей KayKit в Assets/ThirdParty — герой не собран.");
                return false;
            }
            var controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ControllerPath);
            var groundQuad = AssetDatabase.LoadAssetAtPath<Mesh>($"{U.MeshesDir}/GroundQuad.asset");
            var roster = AssetDatabase.LoadAssetAtPath<HeroRoster>(HudBuilder.HeroRosterPath);
            if (controller == null || groundQuad == null || roster == null)
            {
                Debug.LogError($"[Last Stand] Cantor: не найдены {ControllerPath}, GroundQuad или HeroRoster — " +
                               "сначала выполните Last Stand ▸ Gameplay ▸ Build All.");
                return false;
            }

            try
            {
                EditorUtility.DisplayProgressBar("Last Stand — Cantor", "Эффекты…", 0.1f);
                foreach (string dir in new[] { U.DataDir, U.AbilitiesDir, U.UnitsPrefabDir, U.VfxPrefabDir, IconsDir })
                    U.EnsureFolder(dir);
                Vfx vfx = BuildVfx(groundQuad);
                if (vfx == null)
                    return false;

                EditorUtility.DisplayProgressBar("Last Stand — Cantor", "Иконки…", 0.25f);
                Sprite iconQ = Icon("icon_cantor_frog_chorus", AttackColor, IconShape.Frogs);
                Sprite iconW = Icon("icon_cantor_hymn", DefenseColor, IconShape.Plus);
                Sprite iconE = Icon("icon_cantor_wave", TempoColor, IconShape.Wave);
                Sprite iconR = Icon("icon_cantor_anthem", AnthemColor, IconShape.Rings);

                EditorUtility.DisplayProgressBar("Last Stand — Cantor", "Способности…", 0.45f);
                AbilityDefinition[] abilities =
                {
                    BuildFrogChorus(vfx, iconQ), BuildHymn(vfx, iconW), BuildWave(vfx, iconE), BuildAnthem(vfx, iconR)
                };

                EditorUtility.DisplayProgressBar("Last Stand — Cantor", "Префаб…", 0.65f);
                GameObject prefab = BuildPrefab(controller, groundQuad, vfx);

                EditorUtility.DisplayProgressBar("Last Stand — Cantor", "Герой и список героев…", 0.85f);
                HeroDefinition def = BuildDefinition(prefab, abilities);
                AddToRoster(roster, def);

                AssetDatabase.SaveAssets();
                Debug.Log("[Last Stand] Cantor собран: Hero_Cantor.asset, Hero_Cantor.prefab, 4 способности; герой добавлен в HeroRoster.");
                return true;
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        // ================= Эффекты =================

        private static Vfx BuildVfx(Mesh groundQuad)
        {
            var v = new Vfx
            {
                HitSpark = ExistingVfx("VFX_HitSpark"),
                LeapLand = ExistingVfx("VFX_LeapLand"),
                LeapTakeoff = ExistingVfx("VFX_LeapTakeoff"),
                Stun = ExistingVfx("VFX_Stun"),
                UnitDeath = ExistingVfx("VFX_UnitDeath")
            };
            if (v.HitSpark == null || v.LeapLand == null || v.Stun == null || v.UnitDeath == null || v.LeapTakeoff == null)
            {
                Debug.LogError("[Last Stand] Cantor: нет общих эффектов в Prefabs/VFX — сначала выполните Build All.");
                return null;
            }

            v.Frog = BuildFrog();
            v.Ring = GroundVfx("VFX_Cantor_AnthemRing", groundQuad,
                U.Indicator("M_Cantor_AnthemRing", U.FxTexture("ind_range.png"), Color.white, onTop: false, additive: true), Vector3.one);
            v.Hymn = GroundVfx("VFX_Cantor_Hymn", groundQuad,
                U.Indicator("M_Cantor_Hymn", U.FxTexture("sel_ring.png"), new Color(0.45f, 1f, 0.55f, 0.9f), onTop: false, additive: true),
                new Vector3(1.8f, 1f, 1.8f));
            v.Wave = GroundVfx("VFX_Cantor_Wave", groundQuad,
                U.Indicator("M_Cantor_Wave", U.FxTexture("fx_soft.png"), new Color(0.4f, 0.85f, 1f, 0.9f), onTop: false, additive: true),
                new Vector3(3f, 1f, 1.6f));
            return v;
        }

        private static GameObject ExistingVfx(string name) =>
            AssetDatabase.LoadAssetAtPath<GameObject>($"{U.VfxPrefabDir}/{name}.prefab");

        /// <summary>Плоский квад на земле с материалом-индикатором (без VfxLifetime — возвращается в пул кодом).</summary>
        private static GameObject GroundVfx(string name, Mesh quad, Material material, Vector3 scale)
        {
            var go = new GameObject(name);
            go.transform.localScale = scale;
            go.AddComponent<MeshFilter>().sharedMesh = quad;
            var r = go.AddComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = ShadowCastingMode.Off;
            r.receiveShadows = false;
            return U.SavePrefab(go, U.VfxPrefabDir);
        }

        /// <summary>Лягушка-заглушка из сфер (зелёное тело, жёлтые глаза).</summary>
        private static GameObject BuildFrog()
        {
            Material skin = U.Lit("M_Cantor_Frog", new Color(0.36f, 0.72f, 0.3f), 0.55f, 0f, new Color(0.3f, 0.9f, 0.3f), 0.35f);
            Material eye = U.Lit("M_Cantor_FrogEye", new Color(1f, 0.9f, 0.45f), 0.6f, 0f, new Color(1f, 0.85f, 0.35f), 1.2f);
            var root = new GameObject("VFX_Cantor_Frog");
            Sphere(root.transform, "Body", skin, new Vector3(0f, 0f, 0f), new Vector3(0.5f, 0.32f, 0.62f));
            Sphere(root.transform, "Head", skin, new Vector3(0f, 0.08f, 0.26f), new Vector3(0.36f, 0.24f, 0.3f));
            Sphere(root.transform, "EyeL", eye, new Vector3(-0.11f, 0.2f, 0.3f), Vector3.one * 0.1f);
            Sphere(root.transform, "EyeR", eye, new Vector3(0.11f, 0.2f, 0.3f), Vector3.one * 0.1f);
            return U.SavePrefab(root, U.VfxPrefabDir);
        }

        private static void Sphere(Transform parent, string name, Material material, Vector3 position, Vector3 scale)
        {
            GameObject s = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Object.DestroyImmediate(s.GetComponent<Collider>());
            s.name = name;
            s.transform.SetParent(parent, false);
            s.transform.localPosition = position;
            s.transform.localScale = scale;
            var r = s.GetComponent<MeshRenderer>();
            r.sharedMaterial = material;
            r.shadowCastingMode = ShadowCastingMode.Off;
        }

        // ================= Способности =================

        private static FrogChorusAbility BuildFrogChorus(Vfx vfx, Sprite icon)
        {
            var a = U.LoadOrCreate<FrogChorusAbility>($"{U.AbilitiesDir}/Ability_FrogChorus.asset");
            a.displayName = "Frog Chorus";
            a.description = "A chorus of frogs leaps to the target area. When they land, enemies inside take magic damage and are stunned. Switches Cantor to Attack stance (A).";
            a.icon = icon;
            a.element = Element.None;
            a.isUltimate = false;
            a.targeting = AbilityTargeting.Point;
            a.targetTeam = TeamFilter.Enemies;
            a.maxLevel = 4;
            a.castPoint = 0.3f;
            a.castAnimation = string.Empty;
            a.manaCost = new[] { 100f, 110f, 120f, 130f };
            a.cooldown = new[] { 13f, 12f, 11f, 10f };
            a.castRange = new[] { 9f };
            a.areaRadius = new[] { 3.5f };
            a.lineWidth = 0f;
            a.frogCount = 5;
            a.flightTime = 0.5f;
            a.flightTimeSpread = 0.25f;
            a.arcHeight = 2.2f;
            a.damage = new[] { 70f, 110f, 150f, 190f };
            a.damageType = DamageType.Magical;
            a.stunDuration = new[] { 0.6f, 0.8f, 1f, 1.2f };
            a.stun = new StatusEffectData
            {
                id = "stun", duration = 0.6f, isDebuff = true, states = UnitStates.Stunned, attachedVfx = vfx.Stun, vfxHeight = 1.02f
            };
            a.frogVfx = vfx.Frog;
            a.landVfx = vfx.LeapLand;
            a.landVfxScale = 0.4f;
            a.hitVfx = vfx.HitSpark;
            EditorUtility.SetDirty(a);
            return a;
        }

        private static TargetBuffAbility BuildHymn(Vfx vfx, Sprite icon)
        {
            var a = U.LoadOrCreate<TargetBuffAbility>($"{U.AbilitiesDir}/Ability_HymnOfMending.asset");
            a.displayName = "Hymn of Mending";
            a.description = "Sings a healing hymn over an allied hero, an allied creep or himself, greatly increasing health regeneration. Switches Cantor to Defense stance (B).";
            a.icon = icon;
            a.element = Element.None;
            a.isUltimate = false;
            a.targeting = AbilityTargeting.UnitTarget;
            a.targetTeam = TeamFilter.Allies;
            a.maxLevel = 4;
            a.castPoint = 0.2f;
            a.castAnimation = string.Empty;
            a.manaCost = new[] { 70f, 80f, 90f, 100f };
            a.cooldown = new[] { 12f };
            a.castRange = new[] { 7f };
            a.areaRadius = new[] { 0f };
            a.lineWidth = 0f;
            a.buffId = "hymn_of_mending";
            a.duration = new[] { 6f };
            a.healthRegenBonus = new[] { 6f, 10f, 14f, 18f };
            a.auraVfx = vfx.Hymn;
            a.castVfx = vfx.HitSpark;
            EditorUtility.SetDirty(a);
            return a;
        }

        private static ResonantWaveAbility BuildWave(Vfx vfx, Sprite icon)
        {
            var a = U.LoadOrCreate<ResonantWaveAbility>($"{U.AbilitiesDir}/Ability_ResonantWave.asset");
            a.displayName = "Resonant Wave";
            a.description = "Sends a resonant wave forward. Allies it passes are hastened (move and attack speed); enemies are slowed by the same amount. Switches Cantor to Tempo stance (C).";
            a.icon = icon;
            a.element = Element.None;
            a.isUltimate = false;
            a.targeting = AbilityTargeting.Direction;
            a.targetTeam = TeamFilter.All;
            a.maxLevel = 4;
            a.castPoint = 0.25f;
            a.castAnimation = string.Empty;
            a.manaCost = new[] { 80f };
            a.cooldown = new[] { 14f, 13f, 12f, 11f };
            a.castRange = new[] { 10f };
            a.areaRadius = new[] { 0f };
            a.lineWidth = 3f;
            a.travelTime = 0.4f;
            a.vfxHeight = 0.15f;
            a.duration = new[] { 2f };
            a.moveSpeedPercent = new[] { 20f, 25f, 30f, 35f };
            a.attackSpeed = new[] { 25f, 35f, 45f, 55f };
            a.allyBuffId = "resonant_wave_haste";
            a.enemyDebuffId = "resonant_wave_slow";
            a.waveVfx = vfx.Wave;
            a.allyHitVfx = vfx.HitSpark;
            a.enemyHitVfx = vfx.HitSpark;
            EditorUtility.SetDirty(a);
            return a;
        }

        private static AnthemAbility BuildAnthem(Vfx vfx, Sprite icon)
        {
            var a = U.LoadOrCreate<AnthemAbility>($"{U.AbilitiesDir}/Ability_Anthem.asset");
            a.displayName = "Anthem";
            a.description = "Raises an anthem around Cantor. Its effect follows his current stance and changes the moment the stance changes. A: allies deal more attack damage, enemies less. B: allies heal, enemies take magic damage. C: allies run faster, enemies slower.";
            a.icon = icon;
            a.element = Element.None;
            a.isUltimate = true;
            a.targeting = AbilityTargeting.NoTarget;
            a.targetTeam = TeamFilter.All;
            a.maxLevel = 3;
            a.castPoint = 0f;
            a.castAnimation = string.Empty;
            a.manaCost = new[] { 150f, 200f, 250f };
            a.cooldown = new[] { 90f, 80f, 70f };
            a.castRange = new[] { 0f };
            a.areaRadius = new[] { 9f };
            a.lineWidth = 0f;
            a.duration = new[] { 10f };
            a.tickInterval = 0.25f;
            a.damagePercent = new[] { 15f, 22f, 30f };
            a.healPerSecond = new[] { 20f, 30f, 40f };
            a.damagePerSecond = new[] { 20f, 30f, 40f };
            a.damageType = DamageType.Magical;
            a.moveSpeedPercent = new[] { 15f, 20f, 25f };
            a.hasteId = "anthem_haste";
            a.slowId = "anthem_slow";
            a.ringVfx = vfx.Ring;
            a.castVfx = vfx.LeapTakeoff;
            EditorUtility.SetDirty(a);
            return a;
        }

        // ================= Префаб =================

        private static GameObject BuildPrefab(RuntimeAnimatorController controller, Mesh groundQuad, Vfx vfx)
        {
            var root = new GameObject("Hero_Cantor");
            string fbx = $"{ThirdPartyArt.CharactersDir}/{ModelName}.fbx";
            GameObject model = ThirdPartyArt.AddModel(root.transform, fbx, "Model", Vector3.zero, ModelScale);

            // Реквизит: топор и круглый щит, остальное (второй топор, двуручный, кружка) скрыто.
            string[] keep = { "1H_Axe", "Barbarian_Round_Shield" };
            foreach (string slotName in new[] { "handslot.r", "handslot.l" })
            {
                Transform slot = ThirdPartyArt.FindDeep(model.transform, slotName);
                if (slot == null) continue;
                foreach (Transform prop in slot)
                    prop.gameObject.SetActive(Array.IndexOf(keep, prop.name) >= 0);
            }

            // Свой материал-оттенок: общий M_KK_Barbarian (крипы) не меняется.
            Material body = ThirdPartyArt.TexturedMaterial("M_KK_Cantor", $"{ThirdPartyArt.CharactersDir}/barbarian_texture.png", BodyTint, 0.15f);
            ThirdPartyArt.RemapMaterials(model, _ => body);
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
                r.shadowCastingMode = ShadowCastingMode.On;

            Animator character = model.GetComponent<Animator>();
            if (character == null)
                character = model.AddComponent<Animator>();
            character.runtimeAnimatorController = controller;
            character.applyRootMotion = false;
            character.cullingMode = AnimatorCullingMode.CullUpdateTransforms;

            AddSelectionRing(root.transform, groundQuad, 1.5f);

            var unit = root.AddComponent<Unit>();
            NavMeshAgent agent = AddAgent(root, 0.45f, 2f, 6f, 30);
            root.AddComponent<UnitMotor>();
            var attack = root.AddComponent<UnitAttack>();
            U.Set(attack, "impactVfx", vfx.HitSpark);
            var anim = root.AddComponent<UnitAnimator>();
            anim.Configure(model.transform, null);
            U.Set(anim, "model", model.transform);
            U.Set(anim, "weaponPivot", (Object)null);
            ConfigureAnimator(anim, character, fbx);
            root.AddComponent<HeroAbilities>();
            root.AddComponent<HeroController>();
            root.AddComponent<Hero>();
            root.AddComponent<HeroStance>();
            ConfigureStance(root.GetComponent<HeroStance>());
            var death = root.AddComponent<UnitDeathHandler>();
            death.DestroyDelay = 0f;
            death.DeathVfx = vfx.UnitDeath;

            var so = new SerializedObject(unit);
            so.FindProperty("displayName").stringValue = "Cantor";
            so.FindProperty("kind").enumValueIndex = (int)UnitKind.Hero;
            so.FindProperty("radius").floatValue = 0.5f;
            so.FindProperty("barHeight").floatValue = 3.2f;
            so.ApplyModifiedPropertiesWithoutUndo();
            agent.enabled = false;

            return U.SavePrefab(root, U.UnitsPrefabDir);
        }

        /// <summary>Аниматор KayKit: моменты удара/каста меряются по клипам (как у остальных персонажей).</summary>
        private static void ConfigureAnimator(UnitAnimator anim, Animator character, string fbx)
        {
            AnimationClip attackClip = null, castClip = null;
            foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(fbx))
            {
                if (o is not AnimationClip clip) continue;
                if (clip.name == "1H_Melee_Attack_Chop") attackClip = clip;
                else if (clip.name == "Spellcast_Shoot") castClip = clip;
            }
            var so = new SerializedObject(anim);
            so.FindProperty("characterAnimator").objectReferenceValue = character;
            so.FindProperty("attackImpactTime").floatValue = ThirdPartyArt.MeasureImpact(fbx, attackClip, "hand.r", 0.45f);
            so.FindProperty("castImpactTime").floatValue = ThirdPartyArt.MeasureImpact(fbx, castClip, "hand.r", 0.35f);
            so.FindProperty("runAnimSpeed").floatValue = RunAnimSpeed * ModelScale;
            so.FindProperty("footsteps").boolValue = true;
            so.FindProperty("castStateNames").arraySize = 0;
            so.FindProperty("castStateImpacts").arraySize = 0;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void ConfigureStance(HeroStance stance)
        {
            var so = new SerializedObject(stance);
            so.FindProperty("startStance").enumValueIndex = (int)Stance.Defense;
            SerializedProperty map = so.FindProperty("stanceBySlot");
            int[] slots = { (int)Stance.Attack, (int)Stance.Defense, (int)Stance.Tempo, -1 };
            map.arraySize = slots.Length;
            for (int i = 0; i < slots.Length; i++)
                map.GetArrayElementAtIndex(i).intValue = slots[i];
            SerializedProperty colors = so.FindProperty("colors");
            Color[] c = { AttackColor, DefenseColor, TempoColor };
            colors.arraySize = c.Length;
            for (int i = 0; i < c.Length; i++)
                colors.GetArrayElementAtIndex(i).colorValue = c[i];
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        private static void AddSelectionRing(Transform parent, Mesh quad, float size)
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

        private static NavMeshAgent AddAgent(GameObject root, float radius, float height, float speed, int priority)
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

        // ================= Герой и список =================

        private static HeroDefinition BuildDefinition(GameObject prefab, AbilityDefinition[] abilities)
        {
            var def = U.LoadOrCreate<HeroDefinition>(HeroPath);
            def.heroName = "Cantor";
            def.title = "the Chorus Warden";
            def.role = HeroRole.Support;
            def.lore = "A warden of the Dawn whose battle hymns change with his stance: a call to strike, a song to endure, a rhythm to march.";
            // Портреты: свой рендер модели Cantor (оттенок, ракурс, зелёный контровой свет) — карточка и HUD.
            Sprite card = HeroPortraits.Load("cantor");
            Sprite hud = HeroPortraits.LoadHud("cantor");
            if (card == null || hud == null)
                Debug.LogWarning("[Last Stand] Cantor: нет портретов Portraits/portrait_cantor*.png — запустите Render Hero Portraits.");
            def.portrait = hud != null ? hud : card;
            def.cardPortrait = card;
            def.accentColor = DefenseColor;
            def.prefab = prefab;
            // От Aurel: здоровье +15 %, броня +1, урон ниже, остальное как у Aurel.
            def.stats = new UnitStats
            {
                maxHealth = 736f, healthRegen = 2.2f, maxMana = 320f, manaRegen = 1.4f,
                armor = 4f, magicResist = 0.25f, damageMin = 44f, damageMax = 52f, attackRange = 1.4f,
                baseAttackTime = 1.7f, attackSpeed = 110f, attackPoint = 0.35f, attackBackswing = 0.35f,
                moveSpeed = 6.2f, turnRate = 1000f, acquisitionRange = 7f, visionRange = 14f
            };
            // Рост как у Aurel (значения HeroGrowth по умолчанию), здоровье за уровень выше.
            def.growth = new HeroGrowth
            {
                health = 95f, mana = 30f, damage = 2.5f, armor = 0.3f, attackSpeed = 2f, healthRegen = 0.12f, manaRegen = 0.06f
            };
            def.bodyRadius = 0.5f;
            def.barHeight = 3.2f;
            def.abilities = abilities;
            EditorUtility.SetDirty(def);
            return def;
        }

        /// <summary>
        /// Ставит Cantor на место заготовки Lyra (заготовка удаляется). Если заготовки нет и Cantor уже в списке —
        /// ничего не меняет; если нет ни того, ни другого — вставляет Cantor на позицию RosterSlot.
        /// </summary>
        private static void AddToRoster(HeroRoster roster, HeroDefinition def)
        {
            var list = new System.Collections.Generic.List<HeroRoster.Entry>(roster.heroes ?? new HeroRoster.Entry[0]);
            int slot = -1;
            bool hasCantor = false;
            for (int i = 0; i < list.Count; i++)
            {
                HeroRoster.Entry e = list[i];
                if (e != null && e.hero == def) hasCantor = true;
                else if (slot < 0 && e != null && e.hero == null && e.name == ReplacedPlaceholder) slot = i;
            }
            if (slot < 0 && hasCantor)
                return;

            int insertAt = slot >= 0 ? slot : Mathf.Min(RosterSlot, list.Count);
            for (int i = list.Count - 1; i >= 0; i--)
            {
                HeroRoster.Entry e = list[i];
                bool remove = e == null || e.hero == def || (e.hero == null && e.name == ReplacedPlaceholder);
                if (!remove) continue;
                list.RemoveAt(i);
                if (i < insertAt) insertAt--;
            }
            insertAt = Mathf.Clamp(insertAt, 0, list.Count);
            list.Insert(insertAt, new HeroRoster.Entry { hero = def });
            roster.heroes = list.ToArray();
            EditorUtility.SetDirty(roster);
        }

        // ================= Иконки-заглушки =================

        private enum IconShape { Frogs, Plus, Wave, Rings }

        /// <summary>
        /// Простая иконка-заглушка 128×128 (диск в цвете стойки и знак). Существующий файл не перезаписывается —
        /// художник может положить свою иконку под тем же именем.
        /// </summary>
        private static Sprite Icon(string name, Color color, IconShape shape)
        {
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
                    if (Glyph(shape, p)) c = Color.Lerp(color, Color.white, 0.35f);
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

        private static bool Glyph(IconShape shape, Vector2 p)
        {
            switch (shape)
            {
                case IconShape.Frogs:
                    // Пять «лягушек»-точек по дуге.
                    for (int i = 0; i < 5; i++)
                    {
                        float a = Mathf.Lerp(200f, 340f, i / 4f) * Mathf.Deg2Rad;
                        var c = new Vector2(Mathf.Cos(a), Mathf.Sin(a) + 0.55f) * 0.55f;
                        if ((p - c).magnitude < 0.12f) return true;
                    }
                    return false;
                case IconShape.Plus:
                    return (Mathf.Abs(p.x) < 0.12f && Mathf.Abs(p.y) < 0.5f) || (Mathf.Abs(p.y) < 0.12f && Mathf.Abs(p.x) < 0.5f);
                case IconShape.Wave:
                    for (int i = 0; i < 3; i++)
                    {
                        float y = 0.3f - i * 0.3f + Mathf.Sin(p.x * 6f) * 0.08f;
                        if (Mathf.Abs(p.y - y) < 0.05f && Mathf.Abs(p.x) < 0.6f) return true;
                    }
                    return false;
                default:
                    float r = p.magnitude;
                    return Mathf.Abs(r - 0.2f) < 0.05f || Mathf.Abs(r - 0.42f) < 0.04f || Mathf.Abs(r - 0.62f) < 0.03f;
            }
        }
    }
}
