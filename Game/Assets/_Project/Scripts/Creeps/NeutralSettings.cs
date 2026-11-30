using System;
using LastStand.Core;
using UnityEngine;

namespace LastStand.Creeps
{
    /// <summary>Нейтральный крип в лагере: модель (ближний/дальний бой), характеристики, размер.</summary>
    [Serializable]
    public sealed class NeutralCreepSpec
    {
        public string name = "Neutral";
        [Tooltip("Чья модель используется (берётся префаб крипа этого типа из MatchConfig).")]
        public CreepType model = CreepType.Melee;
        [Min(0.3f)] public float scale = 1f;
        public UnitStats stats = new UnitStats();
    }

    /// <summary>Тип лагеря (малый, средний, большой): какие крипы в нём появляются.</summary>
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

    /// <summary>
    /// Нейтральные лагеря леса (как в Dota 2): первое появление, респаун раз в интервал, если лагерь пуст
    /// и в его центре никто не стоит; крипы атакуют только обидчиков и возвращаются домой.
    /// </summary>
    [Serializable]
    public sealed class NeutralSettings
    {
        public bool enabled = true;
        [Tooltip("Время матча первого появления, с.")]
        public float firstSpawnTime = 30f;
        [Tooltip("Проверка респауна каждые N секунд (как в Dota — раз в минуту).")]
        public float respawnInterval = 60f;
        [Tooltip("Если в этом радиусе от центра лагеря кто-то стоит, лагерь не появляется, м.")]
        public float blockRadius = 3.5f;
        [Tooltip("Дальше этого расстояния от лагеря крипы не преследуют и возвращаются, м.")]
        public float leashRadius = 11f;
        [Tooltip("Оттенок моделей нейтралов (умножается на цвет материала).")]
        public Color tint = new Color(0.62f, 0.9f, 0.5f);

        public NeutralCampType[] campTypes = DefaultCampTypes();
        public NeutralCampPlacement[] camps = DefaultCamps();

        // ---------- Значения по умолчанию ----------

        private static UnitStats Melee(float hp, float armor, float dmgMin, float dmgMax, int gold, int xp, float bat = 1.35f) =>
            new UnitStats
            {
                maxHealth = hp, healthRegen = 1f, armor = armor, damageMin = dmgMin, damageMax = dmgMax,
                attackRange = 1.2f, baseAttackTime = bat, attackPoint = 0.4f, attackBackswing = 0.5f,
                moveSpeed = 4.8f, turnRate = 720f, acquisitionRange = 6f, visionRange = 10f,
                goldBounty = gold, xpBounty = xp
            };

        private static UnitStats Ranged(float hp, float armor, float dmgMin, float dmgMax, int gold, int xp) =>
            new UnitStats
            {
                maxHealth = hp, healthRegen = 1f, armor = armor, damageMin = dmgMin, damageMax = dmgMax,
                attackRange = 5f, baseAttackTime = 1.6f, attackPoint = 0.5f, attackBackswing = 0.4f,
                projectileSpeed = 14f, moveSpeed = 4.8f, turnRate = 720f, acquisitionRange = 6f, visionRange = 10f,
                goldBounty = gold, xpBounty = xp
            };

        public static NeutralCampType[] DefaultCampTypes() => new[]
        {
            new NeutralCampType
            {
                name = "Small Camp",
                creeps = new[]
                {
                    new NeutralCreepSpec { name = "Bog Ghoul", scale = 0.9f, stats = Melee(380f, 1f, 16f, 20f, 28, 40) },
                    new NeutralCreepSpec { name = "Bog Ghoul", scale = 0.9f, stats = Melee(380f, 1f, 16f, 20f, 28, 40) },
                }
            },
            new NeutralCampType
            {
                name = "Medium Camp",
                creeps = new[]
                {
                    new NeutralCreepSpec { name = "Grave Warden", stats = Melee(560f, 2f, 22f, 26f, 38, 55) },
                    new NeutralCreepSpec { name = "Grave Warden", stats = Melee(560f, 2f, 22f, 26f, 38, 55) },
                    new NeutralCreepSpec { name = "Hex Caller", model = CreepType.Ranged, stats = Ranged(420f, 0f, 20f, 26f, 42, 60) },
                }
            },
            new NeutralCampType
            {
                name = "Large Camp",
                creeps = new[]
                {
                    new NeutralCreepSpec { name = "Barrow Lord", scale = 1.35f, stats = Melee(1150f, 4f, 42f, 50f, 85, 115, 1.4f) },
                    new NeutralCreepSpec { name = "Grave Warden", stats = Melee(560f, 2f, 22f, 26f, 38, 55) },
                    new NeutralCreepSpec { name = "Grave Warden", stats = Melee(560f, 2f, 22f, 26f, 38, 55) },
                }
            },
        };

        /// <summary>
        /// 8 лагерей: две точки в нижнем лесу Dawn, остальные — зеркала, как у генератора карты
        /// (диагональ и центр). По 4 лагеря на сторону: 2 больших и 2 средних.
        /// Лагеря стоят на полянах рядом с тропами леса (генератор карты расчищает поляну и тропинку к ней),
        /// не ближе ~18 м к центрам башен, ~17 м к осям линий и ~20 м к оси реки.
        /// </summary>
        public static NeutralCampPlacement[] DefaultCamps()
        {
            var quarter = new[]
            {
                new NeutralCampPlacement(new Vector2(-9f, -46f), 1, -30f), // средний, западная часть леса, у тропы к сундуку
                new NeutralCampPlacement(new Vector2(19f, -48f), 2, 31f),  // большой, восточная часть леса, ближе к реке
            };
            var result = new NeutralCampPlacement[quarter.Length * 4];
            int k = 0;
            foreach (NeutralCampPlacement c in quarter)
            {
                Vector2 p = c.position;
                Vector2 diag = new Vector2(p.y, p.x);
                result[k++] = c;
                result[k++] = new NeutralCampPlacement(diag, c.campType, 90f - c.facing);
                result[k++] = new NeutralCampPlacement(-p, c.campType, c.facing + 180f);
                result[k++] = new NeutralCampPlacement(-diag, c.campType, 270f - c.facing);
            }
            return result;
        }
    }
}
