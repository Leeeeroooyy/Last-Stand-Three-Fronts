using LastStand.Heroes;

namespace LastStand.Match
{
    /// <summary>Выбор игрока перед матчем (экран выбора героя → сцена карты).</summary>
    public static class MatchSetup
    {
        /// <summary>Выбранный герой; null — герой по умолчанию из MatchConfig.</summary>
        public static HeroDefinition SelectedHero;
    }
}
