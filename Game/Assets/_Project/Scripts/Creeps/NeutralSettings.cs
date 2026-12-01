using System;
using LastStand.Core;
using UnityEngine;

namespace LastStand.Creeps
{
    /// <summary>
    /// Лесной крип в лагере: модель, оттенок, размер, характеристики и способности.
    /// Если своей модели (prefab) нет, берётся модель крипа линии (model) с оттенком.
    /// </summary>
    [Serializable]
    public sealed class NeutralCreepSpec
    {
        public string name = "Neutral";
        [Tooltip("Своя модель крипа (префаб с Unit/UnitMotor/UnitAttack). Пусто — модель крипа линии.")]
        public GameObject prefab;
        [Tooltip("Если своей модели нет — чья модель используется (берётся префаб крипа этого типа из MatchConfig).")]
        public CreepType model = CreepType.Melee;
        [Tooltip("Оттенок модели. Прозрачный (a = 0) — общий оттенок нейтралов.")]
        public Color tint = new Color(0f, 0f, 0f, 0f);
        [Min(0.3f)] public float scale = 1f;
        public UnitStats stats = new UnitStats();
        public NeutralAbility[] abilities = new NeutralAbility[0];
    }

    /// <summary>Тип лагеря: какие крипы в нём появляются.</summary>
    [Serializable]
    public sealed class NeutralCampType
    {
        public string name = "Camp";
        public NeutralCreepSpec[] creeps = new NeutralCreepSpec[0];
    }

    /// <summary>Лагерь на карте: точка (X, Z) и индекс типа в NeutralSettings.campTypes.</summary>
    [Serializable]
    public struct NeutralCampPlacement
    {
        public Vector2 position;
        public int campType;
        [Tooltip("Куда смотрят крипы, град (0 — на север).")]
        public float facing;

        public NeutralCampPlacement(Vector2 position, int campType, float facing)
        {
            this.position = position;
            this.campType = campType;
            this.facing = facing;
        }
    }

    /// <summary>Эффекты для способностей лесных крипов (собирает VfxFactory; без них способности работают, но без визуала).</summary>
    public struct NeutralVfx
    {
        public GameObject Stun, Burn, Heal, Spores, SpikeBurst, StompImpact, StompTelegraph;
    }

    /// <summary>
    /// Нейтральные лагеря леса (как в Dota 2): первое появление, респаун раз в интервал, если лагерь пуст
    /// и в его центре никто не стоит; крипы атакуют только обидчиков и возвращаются домой.
    /// </summary>
    [Serializable]
    public sealed class NeutralSettings
    {
        public const int OrcWarband = 0, YetiDen = 1, MushroomGrove = 2, DemonCircle = 3;

        public bool enabled = true;
        [Tooltip("Время матча первого появления, с.")]
        public float firstSpawnTime = 30f;
        [Tooltip("Проверка респауна каждые N секунд (как в Dota — раз в минуту).")]
        public float respawnInterval = 60f;
        [Tooltip("Если в этом радиусе от центра лагеря кто-то стоит, лагерь не появляется, м.")]
        public float blockRadius = 3.5f;
        [Tooltip("Дальше этого расстояния от лагеря крипы не преследуют и возвращаются, м.")]
        public float leashRadius = 11f;
        [Tooltip("Общий оттенок моделей нейтралов (если у крипа нет своего).")]
        public Color tint = new Color(0.62f, 0.9f, 0.5f);

        public NeutralCampType[] campTypes = DefaultCampTypes(default);
        public NeutralCampPlacement[] camps = DefaultCamps();

        // ---------- Значения по умолчанию ----------

        private static UnitStats Melee(float hp, float armor, float dmgMin, float dmgMax, int gold, int goldMax, int xp,
            float bat = 1.35f, float speed = 4.8f) =>
            new UnitStats
            {
                maxHealth = hp, healthRegen = 1f, armor = armor, damageMin = dmgMin, damageMax = dmgMax,
                attackRange = 1.2f, baseAttackTime = bat, attackPoint = 0.4f, attackBackswing = 0.5f,
                moveSpeed = speed, turnRate = 720f, acquisitionRange = 6f, visionRange = 10f,
                goldBounty = gold, goldBountyMax = goldMax, xpBounty = xp
            };

        private static UnitStats Ranged(float hp, float armor, float dmgMin, float dmgMax, int gold, int goldMax, int xp) =>
            new UnitStats
            {
                maxHealth = hp, healthRegen = 1f, armor = armor, damageMin = dmgMin, damageMax = dmgMax,
                attackRange = 5f, baseAttackTime = 1.6f, attackPoint = 0.5f, attackBackswing = 0.4f,
                projectileSpeed = 14f, moveSpeed = 4.8f, turnRate = 720f, acquisitionRange = 6f, visionRange = 10f,
                goldBounty = gold, goldBountyMax = goldMax, xpBounty = xp
            };

        private static Color C(float r, float g, float b) => new Color(r, g, b, 1f);

        /// <summary>
        /// Четыре типа лагерей. Модели (prefab) подставляет сборщик ассетов, когда они есть;
        /// до тех пор крипы — модели линии со своим оттенком и размером.
        /// </summary>
        public static NeutralCampType[] DefaultCampTypes(NeutralVfx vfx)
        {
            StatusEffectData Stun(float t) => new StatusEffectData
                { id = "stun", duration = t, isDebuff = true, states = UnitStates.Stunned, attachedVfx = vfx.Stun, vfxHeight = 1.02f };
            StatusEffectData Slow(string id, float percent, float t) => new StatusEffectData
                { id = id, duration = t, isDebuff = true, moveSpeedPercent = -percent };

            var orcBrute = new NeutralCreepSpec
            {
                name = "Orc Brute", tint = C(0.55f, 0.85f, 0.45f), scale = 1.05f,
                stats = Melee(600f, 2f, 22f, 27f, 38, 44, 60)
            };
            var monkroose = new NeutralCreepSpec
            {
                name = "Monkroose", tint = C(0.95f, 0.62f, 0.35f), scale = 0.85f,
                stats = Melee(380f, 0f, 14f, 18f, 28, 34, 45, bat: 1.0f, speed: 5.2f)
            };

            return new[]
            {
                new NeutralCampType
                {
                    name = "Orc Warband",
                    creeps = new[]
                    {
                        orcBrute,
                        orcBrute,
                        new NeutralCreepSpec
                        {
                            name = "Orc Shaman", model = CreepType.Ranged, tint = C(0.95f, 0.72f, 0.4f),
                            stats = Ranged(420f, 1f, 20f, 25f, 42, 48, 65),
                            abilities = new[]
                            {
                                new NeutralAbility
                                {
                                    name = "Mending Chant", kind = NeutralAbilityKind.HealAlly, cooldown = 8f, radius = 9f,
                                    amount = 160f, castTime = 0.6f, healBelow = 0.75f, vfx = vfx.Heal
                                }
                            }
                        },
                    }
                },
                new NeutralCampType
                {
                    name = "Yeti Den",
                    creeps = new[]
                    {
                        new NeutralCreepSpec
                        {
                            name = "Frostpelt Yeti", tint = C(0.82f, 0.95f, 1.15f), scale = 1.2f,
                            stats = Melee(800f, 3f, 28f, 34f, 52, 60, 80, bat: 1.5f),
                            abilities = new[]
                            {
                                new NeutralAbility
                                {
                                    name = "Frost Claws", kind = NeutralAbilityKind.StrikeEffect,
                                    status = Slow("frost_claws", 30f, 1.5f)
                                }
                            }
                        },
                        new NeutralCreepSpec
                        {
                            name = "Monkroose", tint = monkroose.tint, scale = monkroose.scale, stats = monkroose.stats,
                            abilities = new[]
                            {
                                new NeutralAbility
                                {
                                    name = "Pack Frenzy", kind = NeutralAbilityKind.AttackSpeedAura, radius = 7f, amount = 25f
                                }
                            }
                        },
                        monkroose,
                    }
                },
                new NeutralCampType
                {
                    name = "Mushroom Grove",
                    creeps = new[]
                    {
                        new NeutralCreepSpec
                        {
                            name = "Mushroom King", tint = C(0.6f, 0.75f, 1.1f), scale = 1.4f,
                            stats = Melee(1300f, 4f, 42f, 50f, 85, 95, 120, bat: 1.5f),
                            abilities = new[]
                            {
                                new NeutralAbility
                                {
                                    name = "Royal Stomp", kind = NeutralAbilityKind.Stomp, cooldown = 11f, radius = 3.5f,
                                    amount = 70f, castTime = 0.7f, status = Stun(1.2f),
                                    vfx = vfx.StompImpact, vfxScale = 1f,
                                    telegraphVfx = vfx.StompTelegraph, telegraphScale = 2.2f
                                }
                            }
                        },
                        new NeutralCreepSpec
                        {
                            name = "Spore Spitter", model = CreepType.Ranged, tint = C(0.75f, 0.95f, 0.5f),
                            stats = Ranged(450f, 1f, 24f, 30f, 45, 52, 70),
                            abilities = new[]
                            {
                                new NeutralAbility
                                {
                                    name = "Clinging Spores", kind = NeutralAbilityKind.StrikeEffect,
                                    status = Slow("clinging_spores", 15f, 2f)
                                }
                            }
                        },
                        new NeutralCreepSpec
                        {
                            name = "Mushnub", tint = C(1f, 0.88f, 0.68f), scale = 0.8f,
                            stats = Melee(420f, 1f, 18f, 22f, 34, 40, 50),
                            abilities = new[]
                            {
                                new NeutralAbility
                                {
                                    name = "Spore Cloud", kind = NeutralAbilityKind.DeathBurst, radius = 3f, amount = 0f,
                                    status = Slow("spore_cloud", 35f, 2.5f), vfx = vfx.Spores, vfxScale = 1.2f
                                }
                            }
                        },
                    }
                },
                new NeutralCampType
                {
                    name = "Demon Circle",
                    creeps = new[]
                    {
                        new NeutralCreepSpec
                        {
                            name = "Ember Demon", tint = C(1.15f, 0.45f, 0.35f), scale = 1.35f,
                            stats = Melee(1200f, 3f, 40f, 48f, 85, 95, 120, bat: 1.45f),
                            abilities = new[]
                            {
                                new NeutralAbility
                                {
                                    name = "Burning Presence", kind = NeutralAbilityKind.CombatAura, radius = 3.5f,
                                    status = new StatusEffectData
                                    {
                                        id = "ember_burn", duration = 1f, isDebuff = true, damagePerSecond = 18f,
                                        damageType = DamageType.Magical, element = Element.Fire,
                                        attachedVfx = vfx.Burn, vfxHeight = 0.35f
                                    }
                                }
                            }
                        },
                        Spikeling(vfx),
                        Spikeling(vfx),
                    }
                },
            };
        }

        private static NeutralCreepSpec Spikeling(NeutralVfx vfx) => new NeutralCreepSpec
        {
            name = "Spikeling", tint = C(0.5f, 1f, 0.5f), scale = 0.9f,
            stats = Melee(520f, 4f, 20f, 24f, 38, 44, 55),
            abilities = new[]
            {
                new NeutralAbility
                {
                    name = "Spike Burst", kind = NeutralAbilityKind.DeathBurst, radius = 3f, amount = 60f,
                    damageType = DamageType.Physical, vfx = vfx.SpikeBurst, vfxScale = 0.8f
                }
            }
        };

        /// <summary>
        /// 8 лагерей: две точки в нижнем лесу Dawn, остальные — зеркала, как у генератора карты
        /// (диагональ и центр). У каждой стороны по одному лагерю каждого типа:
        /// исходная четверть — Орочий отряд и Грибная роща, отражённая по диагонали — Логово йети и Круг демонов.
        /// Лагеря стоят на полянах рядом с тропами леса (генератор карты расчищает поляну и тропинку к ней),
        /// не ближе ~18 м к центрам башен, ~17 м к осям линий и ~20 м к оси реки.
        /// </summary>
        public static NeutralCampPlacement[] DefaultCamps()
        {
            var quarter = new[]
            {
                // точка, тип в исходной четверти, тип в отражённой по диагонали, поворот
                (pos: new Vector2(-9f, -46f), type: OrcWarband, diagType: YetiDen, facing: -30f),   // средний, у тропы к сундуку
                (pos: new Vector2(19f, -48f), type: MushroomGrove, diagType: DemonCircle, facing: 31f), // большой, ближе к реке
            };
            var result = new NeutralCampPlacement[quarter.Length * 4];
            int k = 0;
            foreach (var c in quarter)
            {
                Vector2 p = c.pos;
                Vector2 diag = new Vector2(p.y, p.x);
                result[k++] = new NeutralCampPlacement(p, c.type, c.facing);
                result[k++] = new NeutralCampPlacement(diag, c.diagType, 90f - c.facing);
                result[k++] = new NeutralCampPlacement(-p, c.type, c.facing + 180f);
                result[k++] = new NeutralCampPlacement(-diag, c.diagType, 270f - c.facing);
            }
            return result;
        }
    }
}
