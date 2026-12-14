using System.Collections.Generic;
using LastStand.Core;
using LastStand.Heroes;
using LastStand.Map;
using LastStand.Match;
using UnityEngine;

namespace LastStand.Bots
{
    /// <summary>
    /// Боты матча: добавить ботов в команды до нужного размера, убрать бота, когда на его место пришёл человек,
    /// и выдать линию. Боты существуют только там, где идёт матч (одиночная игра или сервер), — клиенты сети видят
    /// их героев как обычных чужих героев.
    /// </summary>
    public static class MatchBots
    {
        /// <summary>Номера участников-ботов: BotIdBase + порядковый номер (люди в сети получают номера 1..6).</summary>
        public const int BotIdBase = 100;

        /// <summary>Порядок, в котором команда занимает линии: сначала центр, затем верх и низ.</summary>
        private static readonly Lane[] LaneOrder = { Lane.Mid, Lane.Top, Lane.Bot };

        private static readonly System.Random rng = new System.Random();

        /// <summary>
        /// Добавить ботов в команду. humans — сколько людей в команде (в сети люди появляются позже ботов),
        /// takenHeroes — герои, которых уже выбрали люди (боты стараются их не повторять).
        /// </summary>
        public static void Fill(MatchManager match, MatchBootstrap bootstrap, TeamSide team, int count, int humans,
            BotDifficulty difficulty, ICollection<string> takenHeroes = null)
        {
            if (match == null || bootstrap == null || count <= 0)
                return;
            for (int i = 0; i < count; i++)
            {
                HeroDefinition def = PickHero(match, team, takenHeroes);
                if (def == null)
                {
                    Debug.LogWarning("[Bots] Нет героев для ботов (список героев пуст).");
                    return;
                }
                var player = new MatchPlayer
                {
                    Id = NextId(match),
                    Name = $"{def.heroName} (bot)",
                    Team = team,
                    IsBot = true,
                    // Бот сам решает, кого бить: самостоятельный выбор цели героем ему только мешает.
                    AutoAttack = false
                };
                match.AddPlayer(player);
                Unit hero = bootstrap.SpawnHero(player, def);
                if (hero == null)
                    continue;
                Lane lane = LaneOrder[(humans + i) % LaneOrder.Length];
                BotBrain.Attach(player, lane, difficulty);
                Debug.Log($"[Bots] {player} играет за {def.heroName} на линии {lane}, сложность {difficulty}.");
            }
        }

        /// <summary>Убрать одного бота команды (на его место пришёл человек). false — ботов в команде нет.</summary>
        public static bool RemoveOne(MatchManager match, TeamSide team, out MatchPlayer removed)
        {
            removed = null;
            if (match == null)
                return false;
            IReadOnlyList<MatchPlayer> players = match.Players;
            for (int i = players.Count - 1; i >= 0; i--)
            {
                MatchPlayer p = players[i];
                if (!p.IsBot || p.Team != team)
                    continue;
                removed = p;
                break;
            }
            if (removed == null)
                return false;
            match.RemovePlayer(removed);
            if (removed.Hero != null)
            {
                // Сразу выключаем: герой пропадает из списка юнитов в этом же кадре (и из снимков сети).
                removed.Hero.gameObject.SetActive(false);
                Object.Destroy(removed.Hero.gameObject);
            }
            Debug.Log($"[Bots] {removed} уступил место игроку.");
            return true;
        }

        /// <summary>Сколько ботов в команде.</summary>
        public static int CountBots(MatchManager match, TeamSide team)
        {
            int n = 0;
            if (match != null)
                foreach (MatchPlayer p in match.Players)
                    if (p.IsBot && p.Team == team) n++;
            return n;
        }

        /// <summary>Линия, ближайшая к точке (для героя, которого бот подхватил посреди матча).</summary>
        public static Lane ClosestLane(Vector3 position)
        {
            Lane best = Lane.Mid;
            float bestDistance = float.MaxValue;
            foreach (LanePath path in Object.FindObjectsByType<LanePath>())
            {
                for (int i = 0; i < path.Count; i++)
                {
                    float d = CombatMath.FlatDistance(position, path.GetPoint(i, TeamSide.Dawn));
                    if (d < bestDistance)
                    {
                        bestDistance = d;
                        best = path.Lane;
                    }
                }
            }
            return best;
        }

        private static int NextId(MatchManager match)
        {
            int id = BotIdBase + 1;
            while (match.PlayerById(id) != null)
                id++;
            return id;
        }

        /// <summary>
        /// Случайный герой: сначала тот, которого ещё никто не взял, затем — которого нет в своей команде,
        /// затем — наименее популярный. Без списка героев — герой по умолчанию из MatchConfig.
        /// </summary>
        private static HeroDefinition PickHero(MatchManager match, TeamSide team, ICollection<string> takenHeroes)
        {
            var pool = new List<HeroDefinition>();
            HeroRoster roster = MatchSetup.Roster;
            if (roster != null && roster.heroes != null)
                foreach (HeroRoster.Entry e in roster.heroes)
                    if (e != null && e.Available && !pool.Contains(e.hero))
                        pool.Add(e.hero);
            if (pool.Count == 0)
                return match.Config != null ? match.Config.playerHero : null;

            var usage = new Dictionary<HeroDefinition, int>();
            var ownTeam = new HashSet<HeroDefinition>();
            foreach (HeroDefinition h in pool)
                usage[h] = 0;
            foreach (MatchPlayer p in match.Players)
            {
                if (p.HeroDefinition == null || !usage.ContainsKey(p.HeroDefinition))
                    continue;
                usage[p.HeroDefinition]++;
                if (p.Team == team) ownTeam.Add(p.HeroDefinition);
            }
            if (takenHeroes != null)
                foreach (string name in takenHeroes)
                    foreach (HeroDefinition h in pool)
                        if (h.heroName == name) usage[h]++;

            HeroDefinition best = null;
            int bestScore = int.MaxValue;
            // Перемешиваем, чтобы при равных условиях выбор был случайным.
            for (int i = pool.Count - 1; i > 0; i--)
            {
                int j = rng.Next(i + 1);
                (pool[i], pool[j]) = (pool[j], pool[i]);
            }
            foreach (HeroDefinition h in pool)
            {
                int score = usage[h] * 2 + (ownTeam.Contains(h) ? 3 : 0);
                if (score < bestScore)
                {
                    bestScore = score;
                    best = h;
                }
            }
            return best;
        }
    }
}
