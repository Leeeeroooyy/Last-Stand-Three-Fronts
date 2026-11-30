using LastStand.Audio;
using LastStand.Core;
using LastStand.Match;
using UnityEngine;

namespace LastStand.Economy
{
    /// <summary>
    /// «Выпадение» золота за добивание: монеты подлетают над убитым юнитом и слетаются к герою, плюс звон.
    /// Видит и слышит только игрок, чей герой добил (как в Dota) — чужое золото не отвлекает.
    /// </summary>
    public static class GoldDrop
    {
        public static void Play(Unit victim, Unit receiver, int amount)
        {
            MatchManager match = MatchManager.Instance;
            if (match == null || receiver == null || victim == null || receiver != match.PlayerHero || amount <= 0)
                return;

            GameAudio.PlayGold();
            GameObject prefab = match.Config != null ? match.Config.goldDropVfx : null;
            if (prefab == null)
                return;
            Vector3 from = victim.Position + Vector3.up * Mathf.Max(1f, victim.BarHeight * 0.55f);
            GameObject go = VfxPool.Spawn(prefab, from, Quaternion.identity);
            if (go != null && go.TryGetComponent(out GoldCoinFlight flight))
                flight.Launch(receiver.transform, CoinCount(amount));
        }

        /// <summary>Чем больше золота — тем больше монет (крип ближнего боя ≈ 5, дальнего ≈ 7, герой — 12).</summary>
        public static int CoinCount(int amount) => Mathf.Clamp(Mathf.RoundToInt(amount / 7.5f), 3, 12);
    }
}
