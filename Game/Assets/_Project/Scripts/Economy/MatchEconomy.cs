using System.Collections.Generic;
using LastStand.Core;
using LastStand.Heroes;
using LastStand.Match;
using UnityEngine;

namespace LastStand.Economy
{
    /// <summary>
    /// Награды матча: пассивное золото, золото за добивание, опыт за смерть врагов поблизости,
    /// командное золото за постройки. Добавляется бутстрапом матча.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class MatchEconomy : MonoBehaviour
    {
        private readonly List<HeroProgression> receivers = new List<HeroProgression>(8);
        private EconomySettings settings;
        private float passiveGold;

        public void Initialize(EconomySettings economy) => settings = economy ?? new EconomySettings();

        private void OnEnable() => Unit.AnyDied += OnUnitDied;
        private void OnDisable() => Unit.AnyDied -= OnUnitDied;

        private void Update()
        {
            MatchManager match = MatchManager.Instance;
            if (settings == null || match == null || match.Phase != MatchPhase.Playing)
                return;

            passiveGold += settings.passiveGoldPerSecond * Time.deltaTime;
            int whole = Mathf.FloorToInt(passiveGold);
            if (whole <= 0)
                return;
            passiveGold -= whole;
            IReadOnlyList<HeroProgression> heroes = HeroProgression.Active;
            for (int i = 0; i < heroes.Count; i++)
                heroes[i].AddGold(whole);
        }

        private void OnUnitDied(Unit victim, Unit killer)
        {
            if (settings == null || victim == null)
                return;
            // Душа погибшего героя (Путь души): ни золота, ни опыта — награда в том, что враг вернётся позже.
            if (victim.IsSoul)
                return;

            if (victim.IsHero)
            {
                var victimProgress = victim.GetComponent<HeroProgression>();
                int level = victimProgress != null ? victimProgress.Level : 1;
                HeroProgression killerHero = HeroKiller(victim, killer);
                if (killerHero != null)
                {
                    int bounty = settings.heroKillGoldBase + settings.heroKillGoldPerLevel * level;
                    killerHero.AddGold(bounty, victim.Position);
                    GoldDrop.Play(victim, killerHero.Unit, bounty);
                }
                ShareXp(victim, settings.heroKillXpBase + settings.heroKillXpPerLevel * level);
                return;
            }

            if (victim.IsStructure)
            {
                int teamGold = victim.Kind == UnitKind.Tower ? settings.towerTeamGold
                    : victim.Kind == UnitKind.Barracks ? settings.barracksTeamGold : 0;
                if (teamGold <= 0)
                    return;
                IReadOnlyList<HeroProgression> heroes = HeroProgression.Active;
                for (int i = 0; i < heroes.Count; i++)
                    if (CombatMath.IsEnemy(heroes[i].Unit.Team, victim.Team) && heroes[i].Unit.Team != Map.TeamSide.Neutral)
                        heroes[i].AddGold(teamGold, victim.Position);
                return;
            }

            // Крипы линий и нейтралы: золото — тому герою, кто добил; опыт — всем вражеским героям рядом.
            HeroProgression lastHitter = HeroKiller(victim, killer);
            if (lastHitter != null)
            {
                int bounty = victim.BaseStats.RollGoldBounty();
                lastHitter.AddGold(bounty, victim.Position);
                GoldDrop.Play(victim, lastHitter.Unit, bounty);
            }
            ShareXp(victim, victim.BaseStats.xpBounty);
        }

        private static HeroProgression HeroKiller(Unit victim, Unit killer)
        {
            if (killer == null || !killer.IsHero || !CombatMath.IsEnemy(killer.Team, victim.Team))
                return null;
            return killer.GetComponent<HeroProgression>();
        }

        /// <summary>Опыт поровну всем живым вражеским (для жертвы) героям в радиусе.</summary>
        private void ShareXp(Unit victim, float xp)
        {
            if (xp <= 0f)
                return;
            receivers.Clear();
            IReadOnlyList<HeroProgression> heroes = HeroProgression.Active;
            for (int i = 0; i < heroes.Count; i++)
            {
                Unit u = heroes[i].Unit;
                if (u == null || !u.IsAlive || u == victim || !CombatMath.IsEnemy(u.Team, victim.Team))
                    continue;
                if (CombatMath.FlatDistance(u.Position, victim.Position) <= settings.xpShareRange)
                    receivers.Add(heroes[i]);
            }
            if (receivers.Count == 0)
                return;
            float share = xp / receivers.Count;
            for (int i = 0; i < receivers.Count; i++)
                receivers[i].AddXp(share);
        }
    }
}
