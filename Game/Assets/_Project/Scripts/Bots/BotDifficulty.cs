namespace LastStand.Bots
{
    /// <summary>Сложность ботов: выбирается в одиночной игре на экране выбора героя, в сети — хостом в лобби.</summary>
    public enum BotDifficulty : byte
    {
        Easy = 0,
        Normal = 1,
        Hard = 2
    }

    /// <summary>Чем отличаются уровни сложности: скорость реакции, точность добиваний, смелость, работа в команде.</summary>
    public readonly struct BotTuning
    {
        /// <summary>Как часто бот принимает решения, с.</summary>
        public readonly float ThinkInterval;
        /// <summary>Доля здоровья, ниже которой бот уходит к фонтану.</summary>
        public readonly float RetreatHealth;
        /// <summary>Во сколько раз сила своих рядом должна превышать силу врагов, чтобы начать драку.</summary>
        public readonly float EngageRatio;
        /// <summary>Насколько бот ошибается в оценке «добью ли одним ударом» (0 — точно).</summary>
        public readonly float LastHitError;
        /// <summary>Ждёт ли момента для добивания (иначе просто бьёт самого слабого крипа).</summary>
        public readonly bool WaitsForLastHit;
        /// <summary>Вероятность применить готовую способность, когда это уместно.</summary>
        public readonly float AbilityChance;
        /// <summary>Чистит пачки крипов способностями.</summary>
        public readonly bool FarmsWithAbilities;
        /// <summary>Ходит в лес, когда на линии нечего делать.</summary>
        public readonly bool Jungles;
        /// <summary>Идёт на помощь союзникам и своим башням.</summary>
        public readonly bool HelpsAllies;
        /// <summary>Добивает героя под вражеской башней, если уверен в убийстве.</summary>
        public readonly bool Dives;
        /// <summary>Сколько секунд бот не бросает раненого врага, который убегает.</summary>
        public readonly float ChaseTime;
        /// <summary>С какой секунды матча боты команды собираются на одной линии и толкают её вместе (≤ 0 — никогда).</summary>
        public readonly float GroupAfter;
        /// <summary>Учитывает в оценке драки крипов рядом (они бьют героя, который напал на вражеского героя).</summary>
        public readonly bool CountsCreeps;
        /// <summary>Добивает: не уходит на базу, если почти мёртвый враг рядом и его можно убить прямо сейчас.</summary>
        public readonly bool Commits;

        private BotTuning(float think, float retreat, float engage, float lastHitError, bool waits, float ability,
            bool farmAbilities, bool jungles, bool helps, bool dives, float chase, float groupAfter,
            bool countsCreeps = false, bool commits = false)
        {
            CountsCreeps = countsCreeps;
            Commits = commits;
            ChaseTime = chase;
            GroupAfter = groupAfter;
            ThinkInterval = think;
            RetreatHealth = retreat;
            EngageRatio = engage;
            LastHitError = lastHitError;
            WaitsForLastHit = waits;
            AbilityChance = ability;
            FarmsWithAbilities = farmAbilities;
            Jungles = jungles;
            HelpsAllies = helps;
            Dives = dives;
        }

        public static BotTuning For(BotDifficulty difficulty) => difficulty switch
        {
            BotDifficulty.Easy => new BotTuning(0.5f, 0.35f, 1.6f, 0.35f, false, 0.4f, false, false, false, false, 2.5f, 0f),
            BotDifficulty.Hard => new BotTuning(0.15f, 0.3f, 1.0f, 0f, true, 1f, true, true, true, false, 7f, 600f, true, true),
            _ => new BotTuning(0.25f, 0.3f, 1.15f, 0.08f, true, 0.85f, true, true, true, false, 5f, 600f)
        };

        /// <summary>Название для меню.</summary>
        public static string Label(BotDifficulty difficulty) => difficulty switch
        {
            BotDifficulty.Easy => "EASY",
            BotDifficulty.Hard => "HARD",
            _ => "NORMAL"
        };

        /// <summary>Следующий уровень по кругу (для кнопки в меню).</summary>
        public static BotDifficulty Next(BotDifficulty difficulty) =>
            difficulty == BotDifficulty.Hard ? BotDifficulty.Easy : difficulty + 1;
    }
}
