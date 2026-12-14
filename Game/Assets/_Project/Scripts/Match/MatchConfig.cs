using LastStand.Audio;
using LastStand.Core;
using LastStand.Creeps;
using LastStand.Economy;
using LastStand.Heroes;
using LastStand.Map;
using LastStand.Vision;
using UnityEngine;

namespace LastStand.Match
{
    /// <summary>
    /// Все числа матча в одном ассете: время, волны крипов, характеристики построек, фонтан.
    /// Удобно для балансировки — дизайнер правит один файл.
    /// </summary>
    [CreateAssetMenu(menuName = "Last Stand/Match Config", fileName = "MatchConfig")]
    public sealed class MatchConfig : ScriptableObject
    {
        [Header("Время")]
        [Tooltip("Подготовка до начала матча, с (таймер идёт с минусом).")]
        public float prepTime = 5f;
        [Tooltip("Время первой волны крипов (время матча, с).")]
        public float firstWaveTime;
        public float waveInterval = 30f;

        [Header("Игрок")]
        public TeamSide playerTeam = TeamSide.Dawn;
        public HeroDefinition playerHero;
        [Tooltip("Устарело: время возрождения теперь считается по разделу Respawn (respawn.baseTime и др.). Поле оставлено для совместимости с ассетом и билдером.")]
        public float heroRespawnTime = 6f;

        [Header("Крипы")]
        public CreepDefinition meleeCreep;
        public CreepDefinition rangedCreep;
        [Min(0)] public int meleePerWave = 3;
        [Min(0)] public int rangedPerWave = 1;
        [Tooltip("Усиление крипов, если у врага на линии разрушены соответствующие казармы.")]
        public float megaHealthMultiplier = 1.6f;
        public float megaDamageMultiplier = 1.4f;

        [Header("Башни (T1–T4)")]
        public UnitStats[] towerStats = new UnitStats[4];
        public GameObject towerProjectileDawn;
        public GameObject towerProjectileDusk;

        [Header("Казармы и Ancient")]
        public UnitStats barracksMeleeStats = new UnitStats();
        public UnitStats barracksRangedStats = new UnitStats();
        public UnitStats ancientStats = new UnitStats();

        [Header("Фонтан")]
        public float fountainRadius = 8f;
        [Tooltip("Лечение союзников, % от максимума в секунду.")]
        public float fountainHealPercent = 6f;
        public float fountainManaPercent = 6f;
        [Tooltip("Урон врагам в радиусе фонтана, ед/с.")]
        public float fountainDamagePerSecond = 300f;

        [Header("Экономика: золото, опыт, уровни, магазин")]
        public EconomySettings economy = new EconomySettings();

        [Header("Нейтральные крипы леса")]
        public NeutralSettings neutrals = new NeutralSettings();

        [Header("Возрождение героев и фаза Last Stand")]
        public RespawnSettings respawn = new RespawnSettings();

        [Header("Путь души: душа погибшего героя идёт к святилищу")]
        public SoulPathSettings soulPath = new SoulPathSettings();

        [Header("Погода: дождь, туман, гроза")]
        public WeatherSettings weather = new WeatherSettings();

        [Header("Туман войны")]
        public FogOfWarSettings fogOfWar = new FogOfWarSettings();

        [Header("Эффекты")]
        public GameObject structureDestroyedVfx;
        public GameObject unitDeathVfx;
        [Tooltip("Монеты, вылетающие из убитого юнита к герою игрока, который его добил.")]
        public GameObject goldDropVfx;
        [Tooltip("Все эффекты (Prefabs/VFX) по порядку: по номеру в этом списке сервер сообщает клиентам, какой эффект висит на юните.")]
        public GameObject[] vfxCatalog = new GameObject[0];

        [Header("Звук")]
        public AudioLibrary audio;

        public UnitStats TowerStats(int tier) =>
            towerStats[Mathf.Clamp(tier - 1, 0, towerStats.Length - 1)];

        public GameObject TowerProjectile(TeamSide side) =>
            side == TeamSide.Dusk ? towerProjectileDusk : towerProjectileDawn;
    }
}
