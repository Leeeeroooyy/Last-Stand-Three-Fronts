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
    /// Last Stand ▸ Gameplay ▸ Build Hero Bastion — создаёт или обновляет на месте ассеты героя Bastion
    /// (танк ближнего боя: оглушение щитом, броня союзникам, живучесть при низком здоровье, «крепость»-ультимейт):
    /// эффекты, четыре способности, префаб (KayKit Knight с мечом и ростовым щитом, свой стальной материал и свой
    /// аниматор AC_Bastion — общий AC_Knight героя Aurel не меняется), HeroDefinition, иконки-заглушки, портрет,
    /// и ставит героя на место заготовки Bastion в HeroRoster. Повторный запуск безопасен. Нужен уже выполненный Build All.
    /// </summary>
    public static class BastionBuilder
    {
        public const string HeroPath = U.DataDir + "/Hero_Bastion.asset";
        private const string PlaceholderName = "Bastion";
        private const int RosterSlot = 2;
        private const float ModelScale = 1.1f;

        private static readonly Color Steel = new Color(0.55f, 0.75f, 1f);
        private static readonly Color Oath = new Color(1f, 0.82f, 0.45f);
        private static readonly Color Iron = new Color(0.75f, 0.8f, 0.88f);
        private static readonly Color Fortress = new Color(0.62f, 0.85f, 1f);
        /// <summary>Оттенок текстуры Knight (тот же — у портрета в HeroPortraits).</summary>
        private static readonly Color BodyTint = new Color(0.78f, 0.84f, 0.95f);

        /// <summary>Состояния аниматора для способностей (пишутся в AbilityDefinition.castAnimation).</summary>
        private static class Anim
        {
            public const string Bash = "Skill_ShieldBash";
            public const string Rally = "Skill_RallyingOath";
            public const string Fortress = "Skill_LastBastion";
        }

        private static ThirdPartyArt.CharacterSpec Spec() => new ThirdPartyArt.CharacterSpec
        {
            Model = "Knight", Name = "Bastion", Texture = "knight_texture.png", Tint = BodyTint, Scale = ModelScale,
            KeepProps = new[] { "1H_Sword", "Rectangle_Shield" },
            Attack = new[] { "1H_Melee_Attack_Chop", "1H_Melee_Attack_Slice_Diagonal" }, AttackImpact = 0.45f,
            Cast = new[] { "Spellcast_Shoot" }, CastImpact = 0.35f, RunSpeed = 6f,
            Skills = new[]
            {
                (Anim.Bash, new[] { "Block_Attack", "1H_Melee_Attack_Stab" }, "hand.l"),
                (Anim.Rally, new[] { "Spellcast_Raise", "Cheer" }, "hand.r"),
                (Anim.Fortress, new[] { "Block", "Spellcast_Raise" }, "hand.l")
            }
        };

        private sealed class Vfx
        {
            public GameObject HitSpark, Stun, UnitDeath;
            public GameObject Bash, OathBurst, OathAura, FortressCast, FortressPulse, FortressAura, FortressAlly;
        }

        [MenuItem("Last Stand/Gameplay/Build Hero Bastion", priority = 15)]
        public static void BuildMenu()
        {
            if (!UnityEditor.SceneManagement.EditorSceneManager.SaveCurrentModifiedScenesIfUserWantsTo())
                return;
            if (Build())
                GameplayAssetBuilder.RefreshVfxCatalog();
        }

        /// <summary>Создать/обновить ассеты Bastion. false — не хватает исходных ассетов (см. консоль).</summary>
        public static bool Build()
        {
            if (!ThirdPartyArt.HasCharacters)
            {
                Debug.LogError("[Last Stand] Bastion: нет персонажей KayKit в Assets/ThirdParty — герой не собран.");
                return false;
            }
            var groundQuad = AssetDatabase.LoadAssetAtPath<Mesh>($"{U.MeshesDir}/GroundQuad.asset");
            var roster = AssetDatabase.LoadAssetAtPath<HeroRoster>(HudBuilder.HeroRosterPath);
            if (groundQuad == null || roster == null)
            {
                Debug.LogError("[Last Stand] Bastion: не найдены GroundQuad или HeroRoster — сначала выполните Last Stand ▸ Gameplay ▸ Build All.");
                return false;
            }

            try
            {
                EditorUtility.DisplayProgressBar("Last Stand — Bastion", "Эффекты…", 0.1f);
                foreach (string dir in new[] { U.DataDir, U.AbilitiesDir, U.UnitsPrefabDir, U.VfxPrefabDir })
                    U.EnsureFolder(dir);
                Vfx vfx = BuildVfx();
                if (vfx == null)
                    return false;

                EditorUtility.DisplayProgressBar("Last Stand — Bastion", "Иконки…", 0.25f);
                Sprite iconQ = K.Icon("icon_bastion_shield_bash", Steel, p =>
                {
                    // Контур щита: прямые бока, заострённый низ.
                    bool inside = Mathf.Abs(p.x) < 0.42f && p.y < 0.5f && p.y > -0.62f + Mathf.Abs(p.x) * 0.9f;
                    bool core = Mathf.Abs(p.x) < 0.3f && p.y < 0.38f && p.y > -0.46f + Mathf.Abs(p.x) * 0.9f;
                    return inside && !core || K.Segment(p, new Vector2(0f, 0.3f), new Vector2(0f, -0.35f), 0.05f);
                });
                Sprite iconW = K.Icon("icon_bastion_rallying_oath", Oath,
                    p => K.Segment(p, new Vector2(-0.35f, -0.6f), new Vector2(-0.35f, 0.6f), 0.05f) ||
                         p.x > -0.35f && p.x < 0.45f && p.y > 0.05f && p.y < 0.55f - Mathf.Abs(p.x - 0.05f) * 0.15f &&
                         !(p.x > 0.3f && Mathf.Abs(p.y - 0.3f) < 0.45f - p.x));
                Sprite iconE = K.Icon("icon_bastion_unbroken", Iron,
                    p => K.Segment(p, new Vector2(-0.45f, -0.05f), new Vector2(0f, 0.35f), 0.07f) ||
                         K.Segment(p, new Vector2(0f, 0.35f), new Vector2(0.45f, -0.05f), 0.07f) ||
                         K.Segment(p, new Vector2(-0.45f, -0.4f), new Vector2(0f, 0f), 0.07f) ||
                         K.Segment(p, new Vector2(0f, 0f), new Vector2(0.45f, -0.4f), 0.07f));
                Sprite iconR = K.Icon("icon_bastion_last_bastion", Fortress, p =>
                {
                    // Башня с зубцами.
                    bool body = Mathf.Abs(p.x) < 0.42f && p.y > -0.6f && p.y < 0.3f;
                    bool merlons = p.y >= 0.3f && p.y < 0.55f && Mathf.Abs(p.x) < 0.42f && Mathf.Repeat(p.x + 0.42f, 0.28f) < 0.16f;
                    bool gate = Mathf.Abs(p.x) < 0.13f && p.y > -0.6f && p.y < -0.2f;
                    return (body || merlons) && !gate;
                });

                EditorUtility.DisplayProgressBar("Last Stand — Bastion", "Способности…", 0.45f);
                AbilityDefinition[] abilities =
                {
                    BuildShieldBash(vfx, iconQ), BuildRallyingOath(vfx, iconW), BuildUnbroken(iconE), BuildLastBastion(vfx, iconR)
                };

                EditorUtility.DisplayProgressBar("Last Stand — Bastion", "Префаб…", 0.65f);
                GameObject prefab = BuildPrefab(groundQuad, vfx);

                EditorUtility.DisplayProgressBar("Last Stand — Bastion", "Портрет, герой и список героев…", 0.85f);
                HeroDefinition def = BuildDefinition(prefab, abilities);
                K.PlaceInRoster(roster, def, PlaceholderName, RosterSlot);

                AssetDatabase.SaveAssets();
                Debug.Log("[Last Stand] Bastion собран: Hero_Bastion.asset, Hero_Bastion.prefab, 4 способности; герой в HeroRoster на месте заготовки Bastion.");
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
                UnitDeath = K.ExistingVfx("VFX_UnitDeath")
            };
            if (v.HitSpark == null || v.Stun == null || v.UnitDeath == null)
            {
                Debug.LogError("[Last Stand] Bastion: нет общих эффектов в Prefabs/VFX — сначала выполните Build All.");
                return null;
            }
            v.Bash = K.Recolored("VFX_SpikeBurst", "VFX_Bastion_Bash", Steel);
            v.OathBurst = K.Recolored("VFX_LeapLand", "VFX_Bastion_OathBurst", Oath);
            v.OathAura = K.Recolored("VFX_SunAegis", "VFX_Bastion_OathAura", Oath);
            v.FortressCast = K.Recolored("VFX_SunfallImpact", "VFX_Bastion_FortressCast", Fortress);
            v.FortressPulse = K.Recolored("VFX_LeapLand", "VFX_Bastion_FortressPulse", Fortress);
            v.FortressAura = K.Recolored("VFX_SunAegis", "VFX_Bastion_FortressAura", Fortress);
            v.FortressAlly = K.Recolored("VFX_Burn", "VFX_Bastion_FortressAlly", Fortress);
            return v.Bash != null && v.OathBurst != null && v.OathAura != null && v.FortressCast != null &&
                   v.FortressPulse != null && v.FortressAura != null && v.FortressAlly != null
                ? v
                : null;
        }

        // ================= Способности =================

        private static TargetNukeAbility BuildShieldBash(Vfx vfx, Sprite icon)
        {
            var a = U.LoadOrCreate<TargetNukeAbility>($"{U.AbilitiesDir}/Ability_ShieldBash.asset");
            a.displayName = "Shield Bash";
            a.description = "Bastion slams his tower shield into an adjacent enemy, dealing physical damage and stunning it.";
            a.icon = icon;
            a.element = Element.None;
            a.isUltimate = false;
            a.targeting = AbilityTargeting.UnitTarget;
            a.targetTeam = TeamFilter.Enemies;
            a.maxLevel = 4;
            a.castPoint = 0.25f;
            a.castAnimation = Anim.Bash;
            a.manaCost = new[] { 90f, 95f, 100f, 105f };
            a.cooldown = new[] { 13f, 12f, 11f, 10f };
            a.castRange = new[] { 2.5f };
            a.areaRadius = new[] { 0f };
            a.lineWidth = 0f;
            a.damage = new[] { 70f, 110f, 150f, 190f };
            a.damageType = DamageType.Physical;
            a.projectileSpeed = 0f;
            a.onHit = new StatusEffectData
            {
                id = "stun", duration = 1.2f, isDebuff = true, states = UnitStates.Stunned, attachedVfx = vfx.Stun, vfxHeight = 1.02f
            };
            a.projectileVfx = null;
            a.hitVfx = vfx.Bash;
            EditorUtility.SetDirty(a);
            return a;
        }

        private static AreaBuffAbility BuildRallyingOath(Vfx vfx, Sprite icon)
        {
            var a = U.LoadOrCreate<AreaBuffAbility>($"{U.AbilitiesDir}/Ability_RallyingOath.asset");
            a.displayName = "Rallying Oath";
            a.description = "Bastion raises his sword and renews the oath. He and allies around him gain armor, health regeneration and move speed.";
            a.icon = icon;
            a.element = Element.None;
            a.isUltimate = false;
            a.targeting = AbilityTargeting.NoTarget;
            a.targetTeam = TeamFilter.Allies;
            a.maxLevel = 4;
            a.castPoint = 0.2f;
            a.castAnimation = Anim.Rally;
            a.manaCost = new[] { 70f, 80f, 90f, 100f };
            a.cooldown = new[] { 18f, 16f, 14f, 12f };
            a.castRange = new[] { 0f };
            a.areaRadius = new[] { 6f };
            a.lineWidth = 0f;
            a.buffId = "rallying_oath";
            a.duration = new[] { 5f };
            a.armorBonus = new[] { 3f, 4f, 5f, 6f };
            a.healthRegenBonus = new[] { 4f, 6f, 8f, 10f };
            a.moveSpeedPercent = new[] { 8f, 10f, 12f, 14f };
            a.auraVfx = vfx.OathAura;
            a.castVfx = vfx.OathBurst;
            EditorUtility.SetDirty(a);
            return a;
        }

        private static UnbrokenPassive BuildUnbroken(Sprite icon)
        {
            var a = U.LoadOrCreate<UnbrokenPassive>($"{U.AbilitiesDir}/Ability_Unbroken.asset");
            a.displayName = "Unbroken";
            a.description = "The deeper Bastion is wounded, the harder he holds: he gains armor and health regeneration as his health drops, up to the full bonus at low health.";
            a.icon = icon;
            a.element = Element.None;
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
            a.maxArmor = new[] { 4f, 6f, 8f, 10f };
            a.maxHealthRegen = new[] { 6f, 10f, 14f, 18f };
            a.fullBonusAtHealth = 0.2f;
            EditorUtility.SetDirty(a);
            return a;
        }

        private static FortressAbility BuildLastBastion(Vfx vfx, Sprite icon)
        {
            var a = U.LoadOrCreate<FortressAbility>($"{U.AbilitiesDir}/Ability_LastBastion.asset");
            a.displayName = "Last Bastion";
            a.description = "Bastion drives his shield into the ground: enemies around him take magic damage and are stunned. For the duration he becomes a fortress: enemies near him are slowed and burned, allies near him gain armor, and he gains massive armor and health regeneration.";
            a.icon = icon;
            a.element = Element.None;
            a.isUltimate = true;
            a.targeting = AbilityTargeting.NoTarget;
            a.targetTeam = TeamFilter.Enemies;
            a.maxLevel = 3;
            a.castPoint = 0.3f;
            a.castAnimation = Anim.Fortress;
            a.manaCost = new[] { 150f, 200f, 250f };
            a.cooldown = new[] { 90f, 80f, 70f };
            a.castRange = new[] { 0f };
            a.areaRadius = new[] { 5f };
            a.lineWidth = 0f;
            a.damage = new[] { 100f, 150f, 200f };
            a.damageType = DamageType.Magical;
            a.stunDuration = new[] { 1f, 1.25f, 1.5f };
            a.stun = new StatusEffectData
            {
                id = "stun", duration = 1f, isDebuff = true, states = UnitStates.Stunned, attachedVfx = vfx.Stun, vfxHeight = 1.02f
            };
            a.duration = new[] { 6f, 7f, 8f };
            a.tickInterval = 0.5f;
            a.damagePerSecond = new[] { 30f, 45f, 60f };
            a.inside = new StatusEffectData { id = "last_bastion_ground", duration = 0.75f, isDebuff = true, moveSpeedPercent = -25f };
            a.selfId = "last_bastion";
            a.selfArmor = new[] { 12f, 16f, 20f };
            a.selfHealthRegen = new[] { 10f, 15f, 20f };
            a.allyId = "last_bastion_ally";
            a.allyArmor = new[] { 5f, 7f, 9f };
            a.castVfx = vfx.FortressCast;
            a.pulseVfx = vfx.FortressPulse;
            a.pulseRepeat = 1f;
            a.selfVfx = vfx.FortressAura;
            a.allyVfx = vfx.FortressAlly;
            a.hitVfx = vfx.HitSpark;
            EditorUtility.SetDirty(a);
            return a;
        }

        // ================= Префаб =================

        private static GameObject BuildPrefab(Mesh groundQuad, Vfx vfx)
        {
            var root = new GameObject("Hero_Bastion");
            ThirdPartyArt.CharacterSpec spec = Spec();
            GameObject model = ThirdPartyArt.BuildCharacterModel(root.transform, spec, out Animator character);

            K.AddSelectionRing(root.transform, groundQuad, 1.5f);

            var unit = root.AddComponent<Unit>();
            NavMeshAgent agent = K.AddAgent(root, 0.5f, 2.2f, 5.8f, 30);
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
            so.FindProperty("displayName").stringValue = "Bastion";
            so.FindProperty("kind").enumValueIndex = (int)UnitKind.Hero;
            so.FindProperty("radius").floatValue = 0.5f;
            so.FindProperty("barHeight").floatValue = 3.2f;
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
            def.heroName = "Bastion";
            def.title = "the Iron Oath";
            def.role = HeroRole.Tank;
            def.lore = "A living wall of the Dawn: where Bastion stands, the lane does not fall. He swore never to take a step back, and the deeper the wound, the firmer he stands.";
            (Sprite hud, Sprite card) = K.Portraits("bastion", "Bastion");
            def.portrait = hud;
            def.cardPortrait = card;
            def.accentColor = Steel;
            def.prefab = prefab;
            // Танк ближнего боя: больше всех здоровья и брони, медленнее бег и атака.
            def.stats = new UnitStats
            {
                maxHealth = 720f, healthRegen = 2.5f, maxMana = 280f, manaRegen = 1f,
                armor = 6f, magicResist = 0.25f, damageMin = 44f, damageMax = 52f, attackRange = 1.4f,
                baseAttackTime = 1.7f, attackSpeed = 100f, attackPoint = 0.4f, attackBackswing = 0.4f,
                moveSpeed = 5.8f, turnRate = 900f, acquisitionRange = 7f, visionRange = 14f
            };
            def.growth = new HeroGrowth
            {
                health = 100f, mana = 26f, damage = 2.4f, armor = 0.45f, attackSpeed = 1.5f, healthRegen = 0.15f, manaRegen = 0.05f
            };
            def.bodyRadius = 0.5f;
            def.barHeight = 3.2f;
            def.abilities = abilities;
            EditorUtility.SetDirty(def);
            return def;
        }
    }
}
