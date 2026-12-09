using LastStand.Heroes;

namespace LastStand.Match
{
    /// <summary>Как запускается матч.</summary>
    public enum MatchMode
    {
        /// <summary>Одиночная игра без сети.</summary>
        Offline = 0,
        /// <summary>Этот компьютер — сервер и одновременно игрок.</summary>
        Host = 1,
        /// <summary>Подключение к чужой игре по IP.</summary>
        Client = 2
    }

    /// <summary>Выбор игрока перед матчем (экран выбора героя → сцена карты).</summary>
    public static class MatchSetup
    {
        /// <summary>Выбранный герой; null — герой по умолчанию из MatchConfig.</summary>
        public static HeroDefinition SelectedHero;

        /// <summary>Все герои экрана выбора. По сети герой передаётся именем, сервер ищет его здесь.</summary>
        public static HeroRoster Roster;

        /// <summary>Одиночная игра, хост или клиент.</summary>
        public static MatchMode Mode = MatchMode.Offline;

        /// <summary>Адрес хоста для подключения (режим Client).</summary>
        public static string JoinAddress = "127.0.0.1";

        /// <summary>Порт игры (UDP).</summary>
        public const ushort DefaultPort = 7777;

        /// <summary>Герой по имени (HeroDefinition.heroName) из списка экрана выбора; null — нет такого.</summary>
        public static HeroDefinition FindHero(string heroName)
        {
            if (string.IsNullOrEmpty(heroName))
                return null;
            if (SelectedHero != null && SelectedHero.heroName == heroName)
                return SelectedHero;
            if (Roster == null || Roster.heroes == null)
                return null;
            foreach (HeroRoster.Entry e in Roster.heroes)
                if (e != null && e.Available && e.hero.heroName == heroName)
                    return e.hero;
            return null;
        }
    }
}
