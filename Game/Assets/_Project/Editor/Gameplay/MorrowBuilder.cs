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
    /// Last Stand ▸ Gameplay ▸ Build Hero Morrow — создаёт или обновляет на месте ассеты героя Morrow
    /// (керри ближнего боя, растущий от собранных душ: рывок-удар, волна мертвецов, пассив душ, выброс душ-ультимейт):
    /// эффекты, четыре способности, префаб (KayKit Skeleton_Rogue с двумя костяными клинками, светящиеся глаза,
    /// свой аниматор AC_Skeleton_Rogue), HeroDefinition, иконки-заглушки, портрет, и ставит героя на место заготовки
    /// Morrow в HeroRoster. Повторный запуск безопасен. Нужен уже выполненный Build All.
    /// </summary>
    public static class MorrowBuilder
    {
        public const string HeroPath = U.DataDir + "/Hero_Morrow.asset";
        private const string PlaceholderName = "Morrow";
        private const int RosterSlot = 4;

        private static readonly Color Soul = new Color(0.72f, 0.42f, 1f);
        private static readonly Color Tide = new Color(0.45f, 1f, 0.78f);
        private static readonly Color Rend = new Color(0.85f, 0.35f, 0.95f);
        private static readonly Color Requiem = new Color(0.6f, 0.3f, 1f);
        /// <summary>Свечение глаз (то же — у портрета в HeroPortraits).</summary>
        private static readonly Color EyeGlow = new Color(0.72f, 0.3f, 1f);

        /// <summary>Состояния аниматора для способностей (пишутся в AbilityDefinition.castAnimation).</summary>
        private static class Anim
        {
            public const string Rend = "Skill_SoulRend";
            public const string Tide = "Skill_GraveTide";
            public const string Requiem = "Skill_Requiem";
        }

        private static ThirdPartyArt.CharacterSpec Spec() => new ThirdPartyArt.CharacterSpec
        {
            Model = "Skeleton_Rogue", Texture = "skeleton_texture.png", Scale = 1f,
            Attach = new[] { ("Skeleton_Blade", "handslot.r"), ("Skeleton_Blade", "handslot.l") },
            Attack = new[] { "Dualwield_Melee_Attack_Chop", "Dualwield_Melee_Attack_Slice" }, AttackImpact = 0.4f,
            Cast = new[] { "Spellcast_Shoot" }, CastImpact = 0.35f, RunSpeed = 6f,
            Death = new[] { "Death_C_Skeletons", "Death_A" },
            EyeGlow = EyeGlow,
            Skills = new[]
            {
                (Anim.Rend, new[] { "Dualwield_Melee_Attack_Stab", "1H_Melee_Attack_Stab" }, "hand.r"),
                (Anim.Tide, new[] { "Spellcast_Summon", "Spellcast_Shoot" }, "hand.r"),
                (Anim.Requiem, new[] { "Spellcast_Raise", "Taunt" }, "hand.r")
            }
        };

        private sealed class Vfx
        {
            public GameObject HitSpark, UnitDeath, LeapTakeoff;
            public GameObject RendHit, TideWave, SoulGain, RequiemBlast, Dread;
        }

        [MenuItem("Last Stand/Gameplay/Build Hero Morrow", priority = 16)]
        public static void BuildMenu()
        {
            if (!UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            if (Build())
                GameplayAssetBuilder.RefreshVfxCatalog();
        }

        /// <summary>Создать/обновить ассеты Morrow. false — не хватает исходных ассетов (см. консоль).</summary>
        public static bool Build()
        {
            if (!ThirdPartyArt.HasCharacters)
            {
                Debug.LogError("[Last Stand] Morrow: нет персонажей KayKit в Assets/ThirdParty — герой не собран.");
                return false;
            }
            var groundQuad = AssetDatabase.LoadAssetAtPath<Mesh>($"{U.MeshesDir}/GroundQuad.asset");
            var roster = AssetDatabase.LoadAssetAtPath<HeroRoster>(HudBuilder.HeroRosterPath);
            if (groundQuad == null || roster == null)
            {
                Debug.LogError("[Last Stand] Morrow: не найдены GroundQuad или HeroRoster — сначала выполните Last Stand ▸ Gameplay ▸ Build All.");
                return false;
            }

            try
            {
                EditorUtility.DisplayProgressBar("Last Stand — Morrow", "Эффекты…", 0.1f);
                foreach (string dir in new[] { U.DataDir, U.AbilitiesDir, U.UnitsPrefabDir, U.VfxPrefabDir })
                    U.EnsureFolder(dir);
                Vfx vfx = BuildVfx();
                if (vfx == null)
                    return false;

                EditorUtility.DisplayProgressBar("Last Stand — Morrow", "Иконки…", 0.25f);
                Sprite iconQ = K.Icon("icon_morrow_soul_rend", Rend,
                    p => K.Segment(p, new Vector2(-0.55f, -0.55f), new Vector2(0.5f, 0.5f), 0.06f) ||
                         K.Segment(p, new Vector2(0.55f, -0.55f), new Vector2(-0.5f, 0.5f), 0.06f) ||
                         K.Segment(p, new Vector2(-0.6f, -0.35f), new Vector2(-0.35f, -0.6f), 0.04f) ||
                         K.Segment(p, new Vector2(0.6f, -0.35f), new Vector2(0.35f, -0.6f), 0.04f));
                Sprite iconW = K.Icon("icon_morrow_grave_tide", Tide, p =>
                {
                    for (int i = 0; i < 3; i++)
                    {
                        float y = -0.35f + i * 0.33f + Mathf.Sin((p.x + i * 0.3f) * 6f) * 0.08f;
                        if (Mathf.Abs(p.y - y) < 0.05f && Mathf.Abs(p.x) < 0.6f)
                            return true;
                    }
                    return false;
                });
                Sprite iconE = K.Icon("icon_morrow_soul_harvest", Soul,
                    p => K.Disc(p, new Vector2(-0.3f, -0.2f), 0.14f) || K.Disc(p, new Vector2(0.3f, -0.1f), 0.14f) ||
                         K.Disc(p, new Vector2(0f, 0.3f), 0.14f) ||
                         K.Segment(p, new Vector2(-0.3f, -0.2f), new Vector2(-0.45f, -0.55f), 0.05f) ||
                         K.Segment(p, new Vector2(0.3f, -0.1f), new Vector2(0.45f, -0.5f), 0.05f) ||
                         K.Segment(p, new Vector2(0f, 0.3f), new Vector2(0f, -0.15f), 0.05f));
                Sprite iconR = K.Icon("icon_morrow_requiem", Requiem,
                    p => K.Disc(p, new Vector2(0f, 0.08f), 0.45f) && !K.Disc(p, new Vector2(-0.17f, 0.12f), 0.11f) &&
                         !K.Disc(p, new Vector2(0.17f, 0.12f), 0.11f) && !(p.y < -0.18f && Mathf.Repeat(p.x + 0.5f, 0.16f) < 0.05f) ||
                         Mathf.Abs(p.x) < 0.25f && p.y < -0.3f && p.y > -0.5f && Mathf.Repeat(p.x + 0.5f, 0.16f) >= 0.05f);

                EditorUtility.DisplayProgressBar("Last Stand — Morrow", "Способности…", 0.45f);
                AbilityDefinition[] abilities =
                {
                    BuildSoulRend(vfx, iconQ), BuildGraveTide(vfx, iconW), BuildSoulHarvest(vfx, iconE), BuildRequiem(vfx, iconR)
                };

                EditorUtility.DisplayProgressBar("Last Stand — Morrow", "Префаб…", 0.65f);
                GameObject prefab = BuildPrefab(groundQuad, vfx);

                EditorUtility.DisplayProgressBar("Last Stand — Morrow", "Портрет, герой и список героев…", 0.85f);
                HeroDefinition def = BuildDefinition(prefab, abilities);
                K.PlaceInRoster(roster, def, PlaceholderName, RosterSlot);

                AssetDatabase.SaveAssets();
                Debug.Log("[Last Stand] Morrow собран: Hero_Morrow.asset, Hero_Morrow.prefab, 4 способности; герой в HeroRoster на месте заготовки Morrow.");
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
                UnitDeath = K.ExistingVfx("VFX_UnitDeath"),
                LeapTakeoff = K.ExistingVfx("VFX_LeapTakeoff")
            };
            if (v.HitSpark == null || v.UnitDeath == null || v.LeapTakeoff == null)
            {
                Debug.LogError("[Last Stand] Morrow: нет общих эффектов в Prefabs/VFX — сначала выполните Build All.");
                return null;
            }
            v.RendHit = K.Recolored("VFX_SpikeBurst", "VFX_Morrow_RendHit", Rend);
            v.TideWave = K.Recolored("VFX_SolarLance", "VFX_Morrow_GraveTide", Tide);
            v.SoulGain = K.Recolored("VFX_HitSpark", "VFX_Morrow_SoulGain", Soul);
            v.RequiemBlast = K.Recolored("VFX_SunfallImpact", "VFX_Morrow_Requiem", Requiem);
            v.Dread = K.Recolored("VFX_Burn", "VFX_Morrow_Dread", Requiem);
            return v.RendHit != null && v.TideWave != null && v.SoulGain != null && v.RequiemBlast != null && v.Dread != null ? v : null;
        }

        // ================= Способности =================

        private static SoulRendAbility BuildSoulRend(Vfx vfx, Sprite icon)
        {
            var a = U.LoadOrCreate<SoulRendAbility>($"{U.AbilitiesDir}/Ability_SoulRend.asset");
            a.displayName = "Soul Rend";
            a.description = "Morrow lunges at an enemy and tears at its soul with both blades, dealing physical damage that grows with his harvested souls and slowing the target.";
            a.icon = icon;
            a.element = Element.None;
            a.isUltimate = false;
            a.targeting = AbilityTargeting.UnitTarget;
            a.targetTeam = TeamFilter.Enemies;
            a.maxLevel = 4;
            a.castPoint = 0.15f;
            a.castAnimation = Anim.Rend;
            a.manaCost = new[] { 75f, 80f, 85f, 90f };
            a.cooldown = new[] { 12f, 11f, 10f, 9f };
            a.castRange = new[] { 6f, 7f, 8f, 9f };
            a.areaRadius = new[] { 0f };
            a.lineWidth = 0f;
            a.dashSpeed = 40f;
            a.arcHeight = 0.4f;
            a.strikeReach = 2.5f;
            a.damage = new[] { 60f, 100f, 140f, 180f };
            a.damagePerSoul = new[] { 2f, 3f, 4f, 5f };
            a.damageType = DamageType.Physical;
            a.slowDuration = new[] { 1.5f };
            a.onHit = new StatusEffectData { id = "soul_rend_slow", duration = 1.5f, isDebuff = true, moveSpeedPercent = -30f };
            a.takeoffVfx = vfx.LeapTakeoff;
            a.hitVfx = vfx.RendHit;
            EditorUtility.SetDirty(a);
            return a;
        }

        private static SkillshotAbility BuildGraveTide(Vfx vfx, Sprite icon)
        {
            var a = U.LoadOrCreate<SkillshotAbility>($"{U.AbilitiesDir}/Ability_GraveTide.asset");
            a.displayName = "Grave Tide";
            a.description = "Morrow calls a tide of the restless dead that rolls forward, dealing magic damage to every enemy in its path and slowing them.";
            a.icon = icon;
            a.element = Element.Arcane;
            a.isUltimate = false;
            a.targeting = AbilityTargeting.Direction;
            a.targetTeam = TeamFilter.Enemies;
            a.maxLevel = 4;
            a.castPoint = 0.3f;
            a.castAnimation = Anim.Tide;
            a.manaCost = new[] { 100f, 110f, 120f, 130f };
            a.cooldown = new[] { 13f, 12f, 11f, 10f };
            a.castRange = new[] { 11f };
            a.areaRadius = new[] { 0f };
            a.lineWidth = 2.2f;
            a.damage = new[] { 70f, 120f, 170f, 220f };
            a.damageType = DamageType.Magical;
            a.speed = 18f;
            a.pierce = true;
            a.flightHeight = 0.8f;
            a.onHit = new StatusEffectData { id = "grave_tide_slow", duration = 2f, isDebuff = true, moveSpeedPercent = -35f };
            a.projectileVfx = vfx.TideWave;
            a.hitVfx = vfx.HitSpark;
            a.castVfx = null;
            EditorUtility.SetDirty(a);
            return a;
        }

        private static SoulHarvestPassive BuildSoulHarvest(Vfx vfx, Sprite icon)
        {
            var a = U.LoadOrCreate<SoulHarvestPassive>($"{U.AbilitiesDir}/Ability_SoulHarvest.asset");
            a.displayName = "Soul Harvest";
            a.description = "Every enemy that dies near Morrow, or by his hand anywhere, gives him a soul: bonus attack damage per soul. An enemy hero gives several souls. When Morrow dies, half of his souls slip away.";
            a.icon = icon;
            a.element = Element.Arcane;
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
            a.collectRadius = 9f;
            a.heroSouls = 4;
            a.lossOnDeath = 0.5f;
            a.maxSouls = new[] { 12f, 20f, 28f, 36f };
            a.damagePerSoul = new[] { 1f, 1.5f, 2f, 2.5f };
            a.gainVfx = vfx.SoulGain;
            EditorUtility.SetDirty(a);
            return a;
        }

        private static RequiemAbility BuildRequiem(Vfx vfx, Sprite icon)
        {
            var a = U.LoadOrCreate<RequiemAbility>($"{U.AbilitiesDir}/Ability_Requiem.asset");
            a.displayName = "Requiem";
            a.description = "Morrow unleashes the souls he carries in a scream around him. Enemies nearby take magic damage that grows with his souls and are filled with dread: slowed and unable to attack. The souls return to him.";
            a.icon = icon;
            a.element = Element.Arcane;
            a.isUltimate = true;
            a.targeting = AbilityTargeting.NoTarget;
            a.targetTeam = TeamFilter.Enemies;
            a.maxLevel = 3;
            a.castPoint = 0.5f;
            a.castAnimation = Anim.Requiem;
            a.manaCost = new[] { 150f, 225f, 300f };
            a.cooldown = new[] { 100f, 85f, 70f };
            a.castRange = new[] { 0f };
            a.areaRadius = new[] { 6f };
            a.lineWidth = 0f;
            a.damage = new[] { 100f, 150f, 200f };
            a.damagePerSoul = new[] { 4f, 5f, 6f };
            a.damageType = DamageType.Magical;
            a.dreadDuration = new[] { 1.5f, 2f, 2.5f };
            a.dread = new StatusEffectData
            {
                id = "requiem_dread", duration = 1.5f, isDebuff = true, moveSpeedPercent = -40f, states = UnitStates.Disarmed,
                attachedVfx = vfx.Dread, vfxHeight = 0f
            };
            a.castVfx = vfx.RequiemBlast;
            a.hitVfx = vfx.HitSpark;
            EditorUtility.SetDirty(a);
            return a;
        }

        // ================= Префаб =================

        private static GameObject BuildPrefab(Mesh groundQuad, Vfx vfx)
        {
            var root = new GameObject("Hero_Morrow");
            ThirdPartyArt.CharacterSpec spec = Spec();
            GameObject model = ThirdPartyArt.BuildCharacterModel(root.transform, spec, out Animator character);

            K.AddSelectionRing(root.transform, groundQuad, 1.4f);

            var unit = root.AddComponent<Unit>();
            NavMeshAgent agent = K.AddAgent(root, 0.45f, 2f, 6.2f, 30);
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
            var death = root.AddComponent<UnitDeathHandler>();
            death.DestroyDelay = 0f;
            death.DeathVfx = vfx.UnitDeath;

            var so = new SerializedObject(unit);
            so.FindProperty("displayName").stringValue = "Morrow";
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

        // ================= Герой =================

        private static HeroDefinition BuildDefinition(GameObject prefab, AbilityDefinition[] abilities)
        {
            var def = U.LoadOrCreate<HeroDefinition>(HeroPath);
            def.heroName = "Morrow";
            def.title = "the Grave Tide";
            def.role = HeroRole.Carry;
            def.lore = "A Dusk revenant who grows stronger with every soul on the battlefield. Each fallen foe feeds his blades, and when the tide turns he lets the dead scream through him.";
            (Sprite hud, Sprite card) = K.Portraits("morrow", "Morrow");
            def.portrait = hud;
            def.cardPortrait = card;
            def.accentColor = Soul;
            def.prefab = prefab;
            // Керри ближнего боя: слабый старт (урон растёт от душ), быстрая атака и бег.
            def.stats = new UnitStats
            {
                maxHealth = 580f, healthRegen = 1.6f, maxMana = 260f, manaRegen = 1f,
                armor = 3f, magicResist = 0.25f, damageMin = 40f, damageMax = 46f, attackRange = 1.5f,
                baseAttackTime = 1.6f, attackSpeed = 110f, attackPoint = 0.35f, attackBackswing = 0.35f,
                moveSpeed = 6.2f, turnRate = 1000f, acquisitionRange = 7f, visionRange = 14f
            };
            def.growth = new HeroGrowth
            {
                health = 78f, mana = 24f, damage = 2.8f, armor = 0.35f, attackSpeed = 3f, healthRegen = 0.1f, manaRegen = 0.05f
            };
            def.bodyRadius = 0.45f;
            def.barHeight = 3f;
            def.abilities = abilities;
            EditorUtility.SetDirty(def);
            return def;
        }
    }
}
