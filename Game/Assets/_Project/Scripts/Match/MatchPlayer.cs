using LastStand.Core;
using LastStand.Heroes;
using LastStand.Map;

namespace LastStand.Match
{
    /// <summary>
    /// Участник матча: человек за этим компьютером, игрок по сети или бот. У каждого свой герой и своя команда.
    /// Приказы приходят от участника через PlayerCommands и исполняются над его героем.
    /// </summary>
    public sealed class MatchPlayer
    {
        /// <summary>Номер игрока в матче (в сети — номер подключения).</summary>
        public int Id;
        public string Name;
        public TeamSide Team;
        public HeroDefinition HeroDefinition;
        public Unit Hero;

        /// <summary>Игрок сидит за этим компьютером (его видит HUD, камера, туман войны).</summary>
        public bool IsLocal;
        /// <summary>Героем управляет ИИ.</summary>
        public bool IsBot;

        /// <summary>
        /// Настройки игрока, от которых зависит поведение его героя там, где идёт матч (в сети — на сервере).
        /// Локальный игрок берёт их из своих настроек (GameSettings).
        /// </summary>
        public bool AutoAttack = true;

        public override string ToString() => $"{Name} #{Id} ({Team}{(IsLocal ? ", local" : "")}{(IsBot ? ", bot" : "")})";
    }
}
