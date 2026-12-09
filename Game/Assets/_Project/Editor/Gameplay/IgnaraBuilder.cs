using System;
using LastStand.Abilities;
using LastStand.Core;
using LastStand.EditorTools.ThirdParty;
using LastStand.Heroes;
using LastStand.Units;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using UnityEngine.Rendering;
using K = LastStand.EditorTools.Gameplay.HeroBuilderKit;
using Object = UnityEngine.Object;
using U = LastStand.EditorTools.Gameplay.EditorAssetUtil;

namespace LastStand.EditorTools.Gameplay
{
    /// <summary>
    /// Last Stand ▸ Gameplay ▸ Build Hero Ignara — создаёт или обновляет на месте ассеты героя Ignara
    /// (маг огня дальнего боя): эффекты, четыре способности, префаб (KayKit Mage с жезлом и книгой, свой материал-оттенок,
    /// общий аниматор AC_Mage), HeroDefinition, иконки-заглушки, портрет, и ставит героя на место заготовки Kael
    /// в HeroRoster (в сетке выбора 6 мест). Повторный запуск безопасен. Нужен уже выполненный Build All.
    /// </summary>
    public static class IgnaraBuilder
    {
        public const string HeroPath = U.DataDir + "/Hero_Ignara.asset";
        private const string ModelName = "Mage";
        private const string ControllerPath = ThirdPartyArt.AnimationDir + "/AC_Mage.controller";
        private const string PlaceholderName = "Kael";
        private const int RosterSlot = 5;
        private const float RunAnimSpeed = 5.8f;

        private static readonly Color Ember = new Color(1f, 0.5f, 0.15f);
        private static readonly Color Pillar = new Color(1f, 0.35f, 0.1f);
        private static readonly Color Spirit = new Color(1f, 0.78f, 0.3f);
        private static readonly Color Lance = new Color(1f, 0.22f, 0.12f);
        private static readonly Color BodyTint = new Color(1f, 0.84f, 0.74f);

        private sealed class Vfx
        {
            public GameObject HitSpark, Stun, UnitDeath, FireBurst, Burn;
            public GameObject Wave, Telegraph, LanceBolt, AttackBolt;
        }

        [MenuItem("Last Stand/Gameplay/Build Hero Ignara", priority = 14)]
        public static void BuildMenu()
        {
            if (!UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            Build();
        }

        /// <summary>Создать/обновить ассеты Ignara. false — не хватает исходных ассетов (см. консоль).</summary>
        public static bool Build()
        {
            if (!ThirdPartyArt.HasCharacters)
            {
                Debug.LogError("[Last Stand] Ignara: нет персонажей KayKit в Assets/ThirdParty — герой не собран.");
                return false;
            }
            var controller = AssetDatabase.LoadAssetAtPath<RuntimeAnimatorController>(ControllerPath);
            var groundQuad = AssetDatabase.LoadAssetAtPath<Mesh>($"{U.MeshesDir}/GroundQuad.asset");
            var roster = AssetDatabase.LoadAssetAtPath<HeroRoster>(HudBuilder.HeroRosterPath);
            if (controller == null || groundQuad == null || roster == null)
            {
                Debug.LogError($"[Last Stand] Ignara: не найдены {ControllerPath}, GroundQuad или HeroRoster — " +
                               "сначала выполните Last Stand ▸ Gameplay ▸ Build All.");
                return false;
            }

            try
            {
                EditorUtility.DisplayProgressBar("Last Stand — Ignara", "Эффекты…", 0.1f);
                foreach (string dir in new[] { U.DataDir, U.AbilitiesDir, U.UnitsPrefabDir, U.VfxPrefabDir })
                    U.EnsureFolder(dir);
                Vfx vfx = BuildVfx();
                if (vfx == null)
                    return false;

                EditorUtility.DisplayProgressBar("Last Stand — Ignara", "Иконки…", 0.25f);
                Sprite iconQ = K.Icon("icon_ignara_cinder_wave", Ember, p =>
                {
                    for (int i = 0; i < 3; i++)
                    {
                        float x = -0.4f + i * 0.3f;
                        if (K.Segment(p, new Vector2(x, -0.45f), new Vector2(x + 0.25f, 0f), 0.06f) ||
                            K.Segment(p, new Vector2(x + 0.25f, 0f), new Vector2(x, 0.45f), 0.06f))
                            return true;
                    }
                    return false;
                });
                Sprite iconW = K.Icon("icon_ignara_pillar", Pillar,
                    p => (Mathf.Abs(p.x) < 0.14f && p.y > -0.35f && p.y < 0.6f) || K.Ring(p, new Vector2(0f, -0.4f), 0.4f, 0.05f) && p.y < -0.3f);
                Sprite iconE = K.Icon("icon_ignara_kindled_spirit", Spirit,
                    p => K.Disc(p, new Vector2(0f, -0.12f), 0.28f) ||
                         (p.y > 0f && p.y < 0.6f && Mathf.Abs(p.x) < 0.28f * (1f - p.y / 0.6f)));
                Sprite iconR = K.Icon("icon_ignara_searing_lance", Lance,
                    p => K.Segment(p, new Vector2(-0.6f, -0.6f), new Vector2(0.5f, 0.5f), 0.07f) ||
                         K.Segment(p, new Vector2(0.5f, 0.5f), new Vector2(0.15f, 0.5f), 0.05f) ||
                         K.Segment(p, new Vector2(0.5f, 0.5f), new Vector2(0.5f, 0.15f), 0.05f));

                EditorUtility.DisplayProgressBar("Last Stand — Ignara", "Способности…", 0.45f);
                AbilityDefinition[] abilities =
                {
                    BuildCinderWave(vfx, iconQ), BuildPillar(vfx, iconW), BuildKindled(vfx, iconE), BuildLance(vfx, iconR)
                };

                EditorUtility.DisplayProgressBar("Last Stand — Ignara", "Префаб…", 0.65f);
                GameObject prefab = BuildPrefab(controller, groundQuad, vfx);

                EditorUtility.DisplayProgressBar("Last Stand — Ignara", "Портрет, герой и список героев…", 0.85f);
                HeroDefinition def = BuildDefinition(prefab, abilities);
                K.PlaceInRoster(roster, def, PlaceholderName, RosterSlot);

                AssetDatabase.SaveAssets();
                Debug.Log("[Last Stand] Ignara собрана: Hero_Ignara.asset, Hero_Ignara.prefab, 4 способности; героиня в HeroRoster на месте Kael.");
                return true;
            }
            finally
            {
                EditorUtility.ClearProgressBar();
            }
        }

        // ================= Эффекты =================

        private static Vfx BuildVfx()
        {
            var v = new Vfx
            {
                HitSpark = K.ExistingVfx("VFX_HitSpark"),
                Stun = K.ExistingVfx("VFX_Stun"),
                UnitDeath = K.ExistingVfx("VFX_UnitDeath"),
                FireBurst = K.ExistingVfx("VFX_FireBurst"),
                Burn = K.ExistingVfx("VFX_Burn")
            };
            if (v.HitSpark == null || v.Stun == null || v.UnitDeath == null || v.FireBurst == null || v.Burn == null)
            {
                Debug.LogError("[Last Stand] Ignara: нет общих эффектов в Prefabs/VFX — сначала выполните Build All.");
                return null;
            }
            v.Wave = K.Recolored("VFX_SolarLance", "VFX_Ignara_CinderWave", Ember);
            v.Telegraph = K.Recolored("VFX_SunfallTelegraph", "VFX_Ignara_PillarTelegraph", Pillar);
            v.LanceBolt = K.Recolored("VFX_SolarLance", "VFX_Ignara_SearingLance", Lance);
            v.AttackBolt = K.Recolored("VFX_Projectile_Creep_Dawn", "VFX_Ignara_AttackBolt", Ember);
            return v.Wave != null && v.Telegraph != null && v.LanceBolt != null && v.AttackBolt != null ? v : null;
        }

        // ================= Способности =================

        private static SkillshotAbility BuildCinderWave(Vfx vfx, Sprite icon)
        {
            var a = U.LoadOrCreate<SkillshotAbility>($"{U.AbilitiesDir}/Ability_CinderWave.asset");
            a.displayName = "Cinder Wave";
            a.description = "Ignara sends a rolling wave of cinders forward. It burns every enemy in its path.";
            a.icon = icon;
            a.element = Element.Fire;
            a.isUltimate = false;
            a.targeting = AbilityTargeting.Direction;
            a.targetTeam = TeamFilter.Enemies;
            a.maxLevel = 4;
            a.castPoint = 0.3f;
            a.castAnimation = string.Empty;
            a.manaCost = new[] { 90f, 105f, 120f, 135f };
            a.cooldown = new[] { 9f, 8.5f, 8f, 7.5f };
            a.castRange = new[] { 12f };
            a.areaRadius = new[] { 0f };
            a.lineWidth = 2.4f;
            a.damage = new[] { 85f, 160f, 235f, 310f };
            a.damageType = DamageType.Magical;
            a.speed = 22f;
            a.pierce = true;
            a.flightHeight = 1f;
            a.onHit = new StatusEffectData { id = "cinder_wave", duration = 0f };
            a.projectileVfx = vfx.Wave;
            a.hitVfx = vfx.HitSpark;
            a.castVfx = null;
            EditorUtility.SetDirty(a);
            return a;
        }

        private static DelayedAreaAbility BuildPillar(Vfx vfx, Sprite icon)
        {
            var a = U.LoadOrCreate<DelayedAreaAbility>($"{U.AbilitiesDir}/Ability_PillarOfFlame.asset");
            a.displayName = "Pillar of Flame";
            a.description = "After a short delay a pillar of flame erupts at the target point, dealing magic damage and stunning enemies caught in it.";
            a.icon = icon;
            a.element = Element.Fire;
            a.isUltimate = false;
            a.targeting = AbilityTargeting.Point;
            a.targetTeam = TeamFilter.Enemies;
            a.maxLevel = 4;
            a.castPoint = 0.4f;
            a.castAnimation = string.Empty;
            a.manaCost = new[] { 100f, 110f, 120f, 130f };
            a.cooldown = new[] { 11f, 10f, 9f, 8f };
            a.castRange = new[] { 10f };
            a.areaRadius = new[] { 2.5f };
            a.lineWidth = 0f;
            a.delay = 0.5f;
            a.damage = new[] { 80f, 120f, 160f, 200f };
            a.damageType = DamageType.Magical;
            a.stunDuration = new[] { 1.6f, 1.8f, 2f, 2.2f };
            a.stun = new StatusEffectData
            {
                id = "stun", duration = 1.6f, isDebuff = true, states = UnitStates.Stunned, attachedVfx = vfx.Stun, vfxHeight = 1.02f
            };
            a.telegraphVfx = vfx.Telegraph;
            a.impactVfx = vfx.FireBurst;
            a.hitVfx = vfx.HitSpark;
            EditorUtility.SetDirty(a);
            return a;
        }

        private static KindledSpiritPassive BuildKindled(Vfx vfx, Sprite icon)
        {
            var a = U.LoadOrCreate<KindledSpiritPassive>($"{U.AbilitiesDir}/Ability_KindledSpirit.asset");
            a.displayName = "Kindled Spirit";
            a.description = "Every spell Ignara casts stokes the fire within her: a stack of attack and move speed, up to 3 stacks. Each new spell refreshes all stacks.";
            a.icon = icon;
            a.element = Element.Fire;
            a.isUltimate = false;
            a.targeting = AbilityTargeting.Passive;
            a.targetTeam = TeamFilter.Allies;
            a.maxLevel = 4;
            a.castPoint = 0f;
            a.castAnimation = string.Empty;
            a.manaCost = new[] { 0f };
            a.cooldown = new[] { 0f };
            a.castRange = new[] { 0f };
            a.areaRadius = new[] { 0f };
            a.lineWidth = 0f;
            a.statusId = "kindled_spirit";
            a.maxStacks = 3;
            a.stackDuration = 10f;
            a.attackSpeedPerStack = new[] { 15f, 25f, 35f, 45f };
            a.moveSpeedPercentPerStack = new[] { 2f, 3f, 4f, 5f };
            a.auraVfx = vfx.Burn;
            EditorUtility.SetDirty(a);
            return a;
        }

        private static TargetNukeAbility BuildLance(Vfx vfx, Sprite icon)
        {
            var a = U.LoadOrCreate<TargetNukeAbility>($"{U.AbilitiesDir}/Ability_SearingLance.asset");
            a.displayName = "Searing Lance";
            a.description = "Ignara hurls a white-hot lance of fire at one enemy, dealing massive magic damage.";
            a.icon = icon;
            a.element = Element.Fire;
            a.isUltimate = true;
            a.targeting = AbilityTargeting.UnitTarget;
            a.targetTeam = TeamFilter.Enemies;
            a.maxLevel = 3;
            a.castPoint = 0.4f;
            a.castAnimation = string.Empty;
            a.manaCost = new[] { 280f, 400f, 520f };
            a.cooldown = new[] { 70f, 60f, 50f };
            a.castRange = new[] { 7f };
            a.areaRadius = new[] { 0f };
            a.lineWidth = 0f;
            a.damage = new[] { 450f, 650f, 850f };
            a.damageType = DamageType.Magical;
            a.projectileSpeed = 60f;
            a.onHit = new StatusEffectData { id = "searing_lance", duration = 0f };
            a.projectileVfx = vfx.LanceBolt;
            a.hitVfx = vfx.FireBurst;
            EditorUtility.SetDirty(a);
            return a;
        }

        // ================= Префаб =================

        private static GameObject BuildPrefab(RuntimeAnimatorController controller, Mesh groundQuad, Vfx vfx)
        {
            var root = new GameObject("Hero_Ignara");
            string fbx = $"{ThirdPartyArt.CharactersDir}/{ModelName}.fbx";
            GameObject model = ThirdPartyArt.AddModel(root.transform, fbx, "Model", Vector3.zero, 1f);

            // Реквизит: жезл и открытая книга, посох и прочее скрыто.
            string[] keep = { "1H_Wand", "Spellbook_open" };
            foreach (string slotName in new[] { "handslot.r", "handslot.l" })
            {
                Transform slot = ThirdPartyArt.FindDeep(model.transform, slotName);
                if (slot == null) continue;
                foreach (Transform prop in slot)
                    prop.gameObject.SetActive(Array.IndexOf(keep, prop.name) >= 0);
            }

            // Свой тёплый материал: общий M_KK_Mage (крипы) не меняется.
            Material body = ThirdPartyArt.TexturedMaterial("M_KK_Ignara", $"{ThirdPartyArt.CharactersDir}/mage_texture.png", BodyTint, 0.15f);
            ThirdPartyArt.RemapMaterials(model, _ => body);
            foreach (Renderer r in model.GetComponentsInChildren<Renderer>(true))
                r.shadowCastingMode = ShadowCastingMode.On;

            Animator character = model.GetComponent<Animator>();
            if (character == null)
                character = model.AddComponent<Animator>();
            character.runtimeAnimatorController = controller;
            character.applyRootMotion = false;
            character.cullingMode = AnimatorCullingMode.CullUpdateTransforms;

            var origin = new GameObject("ProjectileOrigin").transform;
            origin.SetParent(root.transform, false);
            origin.localPosition = new Vector3(0.35f, 1.7f, 0.6f);

            K.AddSelectionRing(root.transform, groundQuad, 1.4f);

            var unit = root.AddComponent<Unit>();
            NavMeshAgent agent = K.AddAgent(root, 0.45f, 2f, 6f, 30);
            root.AddComponent<UnitMotor>();
            var attack = root.AddComponent<UnitAttack>();
            U.Set(attack, "projectilePrefab", vfx.AttackBolt);
            U.Set(attack, "projectileOrigin", origin);
            U.Set(attack, "impactVfx", vfx.HitSpark);
            var anim = root.AddComponent<UnitAnimator>();
            anim.Configure(model.transform, null);
            U.Set(anim, "model", model.transform);
            U.Set(anim, "weaponPivot", (Object)null);
            ConfigureAnimator(anim, character, fbx);
            root.AddComponent<HeroAbilities>();
            root.AddComponent<HeroController>();
            root.AddComponent<Hero>();
            var death = root.AddComponent<UnitDeathHandler>();
            death.DestroyDelay = 0f;
            death.DeathVfx = vfx.UnitDeath;

            var so = new SerializedObject(unit);
            so.FindProperty("displayName").stringValue = "Ignara";
            so.FindProperty("kind").enumValueIndex = (int)UnitKind.Hero;
            so.FindProperty("radius").floatValue = 0.45f;
            so.FindProperty("barHeight").floatValue = 3f;
            so.ApplyModifiedPropertiesWithoutUndo();
            agent.enabled = false;

            return U.SavePrefab(root, U.UnitsPrefabDir);
        }

        /// <summary>Аниматор KayKit: моменты атаки и каста меряются по клипу Spellcast_Shoot (рука с жезлом).</summary>
        private static void ConfigureAnimator(UnitAnimator anim, Animator character, string fbx)
        {
            AnimationClip castClip = null;
            foreach (Object o in AssetDatabase.LoadAllAssetsAtPath(fbx))
                if (o is AnimationClip clip && clip.name == "Spellcast_Shoot")
                    castClip = clip;
            float impact = ThirdPartyArt.MeasureImpact(fbx, castClip, "hand.r", 0.4f);
            var so = new SerializedObject(anim);
            so.FindProperty("characterAnimator").objectReferenceValue = character;
            so.FindProperty("attackImpactTime").floatValue = impact;
            so.FindProperty("castImpactTime").floatValue = impact;
            so.FindProperty("runAnimSpeed").floatValue = RunAnimSpeed;
            so.FindProperty("footsteps").boolValue = true;
            so.FindProperty("castStateNames").arraySize = 0;
            so.FindProperty("castStateImpacts").arraySize = 0;
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // ================= Герой =================

        private static HeroDefinition BuildDefinition(GameObject prefab, AbilityDefinition[] abilities)
        {
            var def = U.LoadOrCreate<HeroDefinition>(HeroPath);
            def.heroName = "Ignara";
            def.title = "the Cinder Adept";
            def.role = HeroRole.Support;
            def.lore = "A runaway acolyte of a hearth temple who learned that a flame fed by every word grows hotter. The more spells she weaves, the faster she moves.";
            (Sprite hud, Sprite card) = K.Portraits("ignara", "Ignara");
            def.portrait = hud;
            def.cardPortrait = card;
            def.accentColor = Ember;
            def.prefab = prefab;
            // Хрупкий маг дальнего боя: мало здоровья и брони, много маны, атака снарядом.
            def.stats = new UnitStats
            {
                maxHealth = 540f, healthRegen = 1.5f, maxMana = 420f, manaRegen = 2f,
                armor = 1.5f, magicResist = 0.25f, damageMin = 42f, damageMax = 50f, attackRange = 6.5f,
                baseAttackTime = 1.7f, attackSpeed = 100f, attackPoint = 0.4f, attackBackswing = 0.4f, projectileSpeed = 16f,
                moveSpeed = 6f, turnRate = 1000f, acquisitionRange = 8f, visionRange = 14f
            };
            def.growth = new HeroGrowth
            {
                health = 70f, mana = 40f, damage = 2.6f, armor = 0.25f, attackSpeed = 2.5f, healthRegen = 0.08f, manaRegen = 0.1f
            };
            def.bodyRadius = 0.45f;
            def.barHeight = 3f;
            def.abilities = abilities;
            EditorUtility.SetDirty(def);
            return def;
        }
    }
}
