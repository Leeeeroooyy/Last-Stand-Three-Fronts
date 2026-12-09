using LastStand.Abilities;
using LastStand.Core;
using LastStand.EditorTools.ThirdParty;
using LastStand.Heroes;
using LastStand.Units;
using UnityEditor;
using UnityEngine;
using UnityEngine.AI;
using K = LastStand.EditorTools.Gameplay.HeroBuilderKit;
using U = LastStand.EditorTools.Gameplay.EditorAssetUtil;

namespace LastStand.EditorTools.Gameplay
{
    /// <summary>
    /// Last Stand ▸ Gameplay ▸ Build Hero Vesper — создаёт или обновляет на месте ассеты героя Vesper
    /// (ловкий боец ближнего боя с двумя стойками: «клинок» и «когти»): эффекты, четыре способности,
    /// префаб (KayKit RogueHooded с двумя ножами, свой аниматор AC_RogueHooded), HeroDefinition, иконки-заглушки,
    /// и ставит героя на место заготовки Vesper в HeroRoster. Остальные данные не трогает, повторный запуск безопасен.
    /// Нужен уже выполненный Build All (общие эффекты, материалы, HeroRoster).
    /// </summary>
    public static class VesperBuilder
    {
        public const string HeroPath = U.DataDir + "/Hero_Vesper.asset";
        private const string PlaceholderName = "Vesper";
        private const int RosterSlot = 1;

        private static readonly Color BladeColor = new Color(0.78f, 0.55f, 1f);
        private static readonly Color ClawColor = new Color(0.4f, 0.85f, 0.95f);
        private static readonly Color MarkColor = new Color(0.95f, 0.35f, 0.55f);
        private static readonly Color VeilColor = new Color(0.45f, 0.35f, 0.7f);

        /// <summary>Состояния аниматора для способностей (пишутся в AbilityDefinition.castAnimation).</summary>
        private static class Anim
        {
            public const string Slash = "Skill_EchoSlash";
            public const string Claw = "Skill_GrapplingClaw";
            public const string Veil = "Skill_Veil";
        }

        private static ThirdPartyArt.CharacterSpec Spec() => new ThirdPartyArt.CharacterSpec
        {
            Model = "RogueHooded", Texture = "rogue_texture.png", Scale = 1f,
            KeepProps = new[] { "Knife", "Knife_Offhand" },
            Attack = new[] { "Dualwield_Melee_Attack_Chop", "1H_Melee_Attack_Slice_Diagonal" }, AttackImpact = 0.4f,
            Cast = new[] { "Spellcast_Shoot" }, CastImpact = 0.35f, RunSpeed = 6f,
            Skills = new[]
            {
                (Anim.Slash, new[] { "Dualwield_Melee_Attack_Slice", "1H_Melee_Attack_Slice_Horizontal" }, "hand.r"),
                (Anim.Claw, new[] { "Throw", "1H_Ranged_Shoot" }, "hand.r"),
                (Anim.Veil, new[] { "Spellcast_Raise", "Throw" }, "hand.r")
            }
        };

        private sealed class Vfx
        {
            public GameObject HitSpark, Stun, UnitDeath, LeapTakeoff, LeapLand;
            public GameObject Slash, Mark, Smoke, SmokeBurst, Haste;
        }

        [MenuItem("Last Stand/Gameplay/Build Hero Vesper", priority = 13)]
        public static void BuildMenu()
        {
            if (!UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            Build();
        }

        /// <summary>Создать/обновить ассеты Vesper. false — не хватает исходных ассетов (см. консоль).</summary>
        public static bool Build()
        {
            if (!ThirdPartyArt.HasCharacters)
            {
                Debug.LogError("[Last Stand] Vesper: нет персонажей KayKit в Assets/ThirdParty — герой не собран.");
                return false;
            }
            var groundQuad = AssetDatabase.LoadAssetAtPath<Mesh>($"{U.MeshesDir}/GroundQuad.asset");
            var roster = AssetDatabase.LoadAssetAtPath<HeroRoster>(HudBuilder.HeroRosterPath);
            if (groundQuad == null || roster == null)
            {
                Debug.LogError("[Last Stand] Vesper: не найдены GroundQuad или HeroRoster — сначала выполните Last Stand ▸ Gameplay ▸ Build All.");
                return false;
            }

            try
            {
                EditorUtility.DisplayProgressBar("Last Stand — Vesper", "Эффекты…", 0.1f);
                foreach (string dir in new[] { U.DataDir, U.AbilitiesDir, U.UnitsPrefabDir, U.VfxPrefabDir })
                    U.EnsureFolder(dir);
                Vfx vfx = BuildVfx();
                if (vfx == null)
                    return false;

                EditorUtility.DisplayProgressBar("Last Stand — Vesper", "Иконки…", 0.25f);
                Sprite iconQ = K.Icon("icon_vesper_echo_slash", BladeColor,
                    p => K.Segment(p, new Vector2(-0.55f, -0.45f), new Vector2(0.55f, 0.45f), 0.07f) ||
                         K.Segment(p, new Vector2(-0.55f, -0.05f), new Vector2(0.25f, 0.6f), 0.035f));
                Sprite iconW = K.Icon("icon_vesper_grappling_claw", ClawColor,
                    p => K.Segment(p, new Vector2(-0.55f, -0.55f), new Vector2(0.2f, 0.2f), 0.04f) ||
                         K.Segment(p, new Vector2(0.2f, 0.2f), new Vector2(0.55f, 0.25f), 0.05f) ||
                         K.Segment(p, new Vector2(0.2f, 0.2f), new Vector2(0.25f, 0.55f), 0.05f) ||
                         K.Segment(p, new Vector2(0.2f, 0.2f), new Vector2(0.5f, 0.5f), 0.05f));
                Sprite iconE = K.Icon("icon_vesper_raven_mark", MarkColor,
                    p => Mathf.Abs(p.x) + Mathf.Abs(p.y) < 0.5f && Mathf.Abs(p.x) + Mathf.Abs(p.y) > 0.36f || K.Disc(p, Vector2.zero, 0.12f));
                Sprite iconR = K.Icon("icon_vesper_ravens_veil", VeilColor,
                    p => K.Disc(p, new Vector2(-0.25f, -0.1f), 0.28f) || K.Disc(p, new Vector2(0.2f, -0.15f), 0.3f) ||
                         K.Disc(p, new Vector2(0f, 0.2f), 0.26f));

                EditorUtility.DisplayProgressBar("Last Stand — Vesper", "Способности…", 0.45f);
                AbilityDefinition[] abilities =
                {
                    BuildEchoSlash(vfx, iconQ), BuildClaw(vfx, iconW), BuildMark(vfx, iconE), BuildVeil(vfx, iconR)
                };

                EditorUtility.DisplayProgressBar("Last Stand — Vesper", "Префаб…", 0.65f);
                GameObject prefab = BuildPrefab(groundQuad, vfx);

                EditorUtility.DisplayProgressBar("Last Stand — Vesper", "Герой и список героев…", 0.85f);
                HeroDefinition def = BuildDefinition(prefab, abilities);
                K.PlaceInRoster(roster, def, PlaceholderName, RosterSlot);

                AssetDatabase.SaveAssets();
                Debug.Log("[Last Stand] Vesper собран: Hero_Vesper.asset, Hero_Vesper.prefab, 4 способности; герой в HeroRoster.");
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
                LeapTakeoff = K.ExistingVfx("VFX_LeapTakeoff"),
                LeapLand = K.ExistingVfx("VFX_LeapLand")
            };
            if (v.HitSpark == null || v.Stun == null || v.UnitDeath == null || v.LeapTakeoff == null || v.LeapLand == null)
            {
                Debug.LogError("[Last Stand] Vesper: нет общих эффектов в Prefabs/VFX — сначала выполните Build All.");
                return null;
            }
            v.Slash = K.Recolored("VFX_SolarLance", "VFX_Vesper_Slash", BladeColor);
            v.Mark = K.Recolored("VFX_SpikeBurst", "VFX_Vesper_MarkBurst", MarkColor);
            v.Smoke = K.Recolored("VFX_SporeCloud", "VFX_Vesper_Smoke", new Color(0.32f, 0.26f, 0.45f));
            v.SmokeBurst = K.Recolored("VFX_LeapLand", "VFX_Vesper_SmokeBurst", VeilColor);
            v.Haste = K.Recolored("VFX_Burn", "VFX_Vesper_Haste", VeilColor);
            return v.Slash != null && v.Mark != null && v.Smoke != null && v.SmokeBurst != null && v.Haste != null ? v : null;
        }

        // ================= Способности =================

        private static EchoSlashAbility BuildEchoSlash(Vfx vfx, Sprite icon)
        {
            var a = U.LoadOrCreate<EchoSlashAbility>($"{U.AbilitiesDir}/Ability_EchoSlash.asset");
            a.displayName = "Echo Slash";
            a.description = "Vesper cuts through a line in front of her. A moment later the cut echoes along the same line, dealing part of the damage again and slowing. Switches to Blade stance (A): bonus attack damage.";
            a.icon = icon;
            a.element = Element.None;
            a.isUltimate = false;
            a.targeting = AbilityTargeting.Direction;
            a.targetTeam = TeamFilter.Enemies;
            a.maxLevel = 4;
            a.castPoint = 0.2f;
            a.castAnimation = Anim.Slash;
            a.manaCost = new[] { 70f, 80f, 90f, 100f };
            a.cooldown = new[] { 9f, 8f, 7f, 6f };
            a.castRange = new[] { 6f };
            a.areaRadius = new[] { 0f };
            a.lineWidth = 2.2f;
            a.damage = new[] { 60f, 100f, 140f, 180f };
            a.damageType = DamageType.Physical;
            a.echoDelay = 0.6f;
            a.echoPercent = new[] { 60f };
            a.echoSlowDuration = new[] { 1f, 1.2f, 1.4f, 1.6f };
            a.echoSlow = new StatusEffectData { id = "echo_slash_slow", duration = 1f, isDebuff = true, moveSpeedPercent = -35f };
            a.slashVfx = vfx.Slash;
            a.sweepTime = 0.12f;
            a.vfxHeight = 1f;
            a.hitVfx = vfx.HitSpark;
            EditorUtility.SetDirty(a);
            return a;
        }

        private static LeapAbility BuildClaw(Vfx vfx, Sprite icon)
        {
            var a = U.LoadOrCreate<LeapAbility>($"{U.AbilitiesDir}/Ability_GrapplingClaw.asset");
            a.displayName = "Grappling Claw";
            a.description = "Vesper hurls a claw on a chain and pulls herself to the target point. Enemies where she lands take damage and are briefly stunned. Switches to Claws stance (B): bonus attack speed.";
            a.icon = icon;
            a.element = Element.None;
            a.isUltimate = false;
            a.targeting = AbilityTargeting.Point;
            a.targetTeam = TeamFilter.Enemies;
            a.maxLevel = 4;
            a.castPoint = 0.2f;
            a.castAnimation = Anim.Claw;
            a.manaCost = new[] { 80f };
            a.cooldown = new[] { 16f, 14f, 12f, 10f };
            a.castRange = new[] { 8f, 9f, 10f, 11f };
            a.areaRadius = new[] { 2f };
            a.lineWidth = 0f;
            a.leapSpeed = 34f;
            a.arcHeight = 0.6f;
            a.damage = new[] { 50f, 80f, 110f, 140f };
            a.damageType = DamageType.Physical;
            a.onLand = new StatusEffectData
            {
                id = "stun", duration = 0.4f, isDebuff = true, states = UnitStates.Stunned, attachedVfx = vfx.Stun, vfxHeight = 1.02f
            };
            a.takeoffVfx = vfx.LeapTakeoff;
            a.landVfx = vfx.LeapLand;
            a.hitVfx = vfx.HitSpark;
            EditorUtility.SetDirty(a);
            return a;
        }

        private static RavenMarkPassive BuildMark(Vfx vfx, Sprite icon)
        {
            var a = U.LoadOrCreate<RavenMarkPassive>($"{U.AbilitiesDir}/Ability_RavenMark.asset");
            a.displayName = "Raven Mark";
            a.description = "Vesper's attacks leave raven marks on an enemy. Every fourth hit on the same enemy tears the marks open: bonus physical damage and a slow. Marks fade after 5 seconds without hits.";
            a.icon = icon;
            a.element = Element.None;
            a.isUltimate = false;
            a.targeting = AbilityTargeting.Passive;
            a.targetTeam = TeamFilter.Enemies;
            a.maxLevel = 4;
            a.castPoint = 0f;
            a.castAnimation = string.Empty;
            a.manaCost = new[] { 0f };
            a.cooldown = new[] { 0f };
            a.castRange = new[] { 0f };
            a.areaRadius = new[] { 0f };
            a.lineWidth = 0f;
            a.hitsToDetonate = 4;
            a.markDuration = 5f;
            a.bonusDamage = new[] { 40f, 70f, 100f, 130f };
            a.damageType = DamageType.Physical;
            a.slowDuration = new[] { 1.2f, 1.4f, 1.6f, 1.8f };
            a.slow = new StatusEffectData { id = "raven_mark_slow", duration = 1.2f, isDebuff = true, moveSpeedPercent = -40f };
            a.detonateVfx = vfx.Mark;
            EditorUtility.SetDirty(a);
            return a;
        }

        private static VeilAbility BuildVeil(Vfx vfx, Sprite icon)
        {
            var a = U.LoadOrCreate<VeilAbility>($"{U.AbilitiesDir}/Ability_RavensVeil.asset");
            a.displayName = "Raven's Veil";
            a.description = "Vesper bursts into a cloud of black feathers and smoke. Enemies around her take magic damage and any raven marks on them tear open at once. Enemies inside the cloud are slowed and silenced; Vesper gains move and attack speed.";
            a.icon = icon;
            a.element = Element.None;
            a.isUltimate = true;
            a.targeting = AbilityTargeting.NoTarget;
            a.targetTeam = TeamFilter.Enemies;
            a.maxLevel = 3;
            a.castPoint = 0.15f;
            a.castAnimation = Anim.Veil;
            a.manaCost = new[] { 125f, 175f, 225f };
            a.cooldown = new[] { 80f, 70f, 60f };
            a.castRange = new[] { 0f };
            a.areaRadius = new[] { 5f };
            a.lineWidth = 0f;
            a.duration = new[] { 4f, 5f, 6f };
            a.tickInterval = 0.25f;
            a.damage = new[] { 100f, 175f, 250f };
            a.damageType = DamageType.Magical;
            a.inside = new StatusEffectData
            {
                id = "veil_smoke", duration = 0.6f, isDebuff = true, moveSpeedPercent = -30f, states = UnitStates.Silenced
            };
            a.hasteDuration = new[] { 4f, 5f, 6f };
            a.hasteMovePercent = new[] { 20f, 25f, 30f };
            a.hasteAttackSpeed = new[] { 40f, 60f, 80f };
            a.hasteId = "veil_haste";
            a.cloudVfx = vfx.Smoke;
            a.cloudRepeat = 1.2f;
            a.castVfx = vfx.SmokeBurst;
            a.hitVfx = vfx.HitSpark;
            a.hasteVfx = vfx.Haste;
            EditorUtility.SetDirty(a);
            return a;
        }

        // ================= Префаб =================

        private static GameObject BuildPrefab(Mesh groundQuad, Vfx vfx)
        {
            var root = new GameObject("Hero_Vesper");
            ThirdPartyArt.CharacterSpec spec = Spec();
            GameObject model = ThirdPartyArt.BuildCharacterModel(root.transform, spec, out Animator character);

            K.AddSelectionRing(root.transform, groundQuad, 1.4f);

            var unit = root.AddComponent<Unit>();
            NavMeshAgent agent = K.AddAgent(root, 0.45f, 2f, 6f, 30);
            root.AddComponent<UnitMotor>();
            var attack = root.AddComponent<UnitAttack>();
            U.Set(attack, "impactVfx", vfx.HitSpark);
            var anim = root.AddComponent<UnitAnimator>();
            anim.Configure(model.transform, null);
            U.Set(anim, "model", model.transform);
            U.Set(anim, "weaponPivot", (Object)null);
            ConfigureAnimator(anim, character, spec);
            root.AddComponent<HeroAbilities>();
            root.AddComponent<HeroController>();
            root.AddComponent<Hero>();
            ConfigureStance(root.AddComponent<HeroStance>());
            ConfigureStanceBonus(root.AddComponent<StanceStatBonus>());
            var death = root.AddComponent<UnitDeathHandler>();
            death.DestroyDelay = 0f;
            death.DeathVfx = vfx.UnitDeath;

            var so = new SerializedObject(unit);
            so.FindProperty("displayName").stringValue = "Vesper";
            so.FindProperty("kind").enumValueIndex = (int)UnitKind.Hero;
            so.FindProperty("radius").floatValue = 0.45f;
            so.FindProperty("barHeight").floatValue = 3f;
            so.ApplyModifiedPropertiesWithoutUndo();
            agent.enabled = false;

            return U.SavePrefab(root, U.UnitsPrefabDir);
        }

        private static void ConfigureAnimator(UnitAnimator anim, Animator character, ThirdPartyArt.CharacterSpec spec)
        {
            var so = new SerializedObject(anim);
            so.FindProperty("characterAnimator").objectReferenceValue = character;
            so.FindProperty("attackImpactTime").floatValue = spec.AttackImpact;
            so.FindProperty("castImpactTime").floatValue = spec.CastImpact;
            so.FindProperty("runAnimSpeed").floatValue = spec.RunSpeed * spec.Scale;
            so.FindProperty("footsteps").boolValue = true;
            SerializedProperty names = so.FindProperty("castStateNames");
            SerializedProperty impacts = so.FindProperty("castStateImpacts");
            names.arraySize = spec.Skills.Length;
            impacts.arraySize = spec.Skills.Length;
            for (int i = 0; i < spec.Skills.Length; i++)
            {
                names.GetArrayElementAtIndex(i).stringValue = spec.Skills[i].state;
                impacts.GetArrayElementAtIndex(i).floatValue = i < spec.SkillImpacts.Length ? spec.SkillImpacts[i] : spec.CastImpact;
            }
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>Q переводит в стойку «клинок» (A), W — в «когти» (B); E и R стойку не меняют.</summary>
        private static void ConfigureStance(HeroStance stance)
        {
            var so = new SerializedObject(stance);
            so.FindProperty("startStance").enumValueIndex = (int)Stance.Attack;
            SerializedProperty map = so.FindProperty("stanceBySlot");
            int[] slots = { (int)Stance.Attack, (int)Stance.Defense, -1, -1 };
            map.arraySize = slots.Length;
            for (int i = 0; i < slots.Length; i++)
                map.GetArrayElementAtIndex(i).intValue = slots[i];
            SerializedProperty colors = so.FindProperty("colors");
            Color[] c = { BladeColor, ClawColor, VeilColor };
            colors.arraySize = c.Length;
            for (int i = 0; i < c.Length; i++)
                colors.GetArrayElementAtIndex(i).colorValue = c[i];
            SerializedProperty names = so.FindProperty("names");
            string[] n = { "BLADE", "CLAWS", "VEIL" };
            names.arraySize = n.Length;
            for (int i = 0; i < n.Length; i++)
                names.GetArrayElementAtIndex(i).stringValue = n[i];
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        /// <summary>«Клинок»: +18 к урону атаки. «Когти»: +45 к скорости атаки.</summary>
        private static void ConfigureStanceBonus(StanceStatBonus bonus)
        {
            var so = new SerializedObject(bonus);
            SerializedProperty list = so.FindProperty("bonusByStance");
            list.arraySize = 3;
            for (int i = 0; i < 3; i++)
            {
                SerializedProperty e = list.GetArrayElementAtIndex(i);
                e.FindPropertyRelative("damage").floatValue = i == 0 ? 18f : 0f;
                e.FindPropertyRelative("attackSpeed").floatValue = i == 1 ? 45f : 0f;
            }
            so.ApplyModifiedPropertiesWithoutUndo();
        }

        // ================= Герой =================

        private static HeroDefinition BuildDefinition(GameObject prefab, AbilityDefinition[] abilities)
        {
            var def = U.LoadOrCreate<HeroDefinition>(HeroPath);
            def.heroName = "Vesper";
            def.title = "the Dusk Blade";
            def.role = HeroRole.Carry;
            def.lore = "A raven-sworn duelist who fights in two disciplines: the long blade for cutting lines, the claws for closing in. Her marks never fade before the debt is paid.";
            (Sprite hud, Sprite card) = K.Portraits("vesper", "Vesper");
            def.portrait = hud;
            def.cardPortrait = card;
            def.accentColor = BladeColor;
            def.prefab = prefab;
            // Ловкий боец: здоровья меньше, чем у Aurel, атака быстрее, бег быстрее.
            def.stats = new UnitStats
            {
                maxHealth = 600f, healthRegen = 1.8f, maxMana = 280f, manaRegen = 1.2f,
                armor = 4f, magicResist = 0.25f, damageMin = 46f, damageMax = 52f, attackRange = 1.4f,
                baseAttackTime = 1.6f, attackSpeed = 115f, attackPoint = 0.3f, attackBackswing = 0.3f,
                moveSpeed = 6.4f, turnRate = 1000f, acquisitionRange = 7f, visionRange = 14f
            };
            def.growth = new HeroGrowth
            {
                health = 80f, mana = 26f, damage = 3f, armor = 0.4f, attackSpeed = 3f, healthRegen = 0.1f, manaRegen = 0.05f
            };
            def.bodyRadius = 0.45f;
            def.barHeight = 3f;
            def.abilities = abilities;
            EditorUtility.SetDirty(def);
            return def;
        }
    }
}
