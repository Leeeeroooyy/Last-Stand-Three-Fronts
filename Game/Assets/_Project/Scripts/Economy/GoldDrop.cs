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
        /// <summary>Герою начислено золото за добивание: где и сколько (сервер пересылает владельцу героя).</summary>
        public static event System.Action<Unit, Vector3, int> Awarded;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Awarded = null;

        public static void Play(Unit victim, Unit receiver, int amount)
        {
            if (receiver == null || victim == null || amount <= 0)
                return;
            Vector3 from = victim.Position + Vector3.up * Mathf.Max(1f, victim.BarHeight * 0.55f);
            Awarded?.Invoke(receiver, from, amount);
            PlayAt(from, receiver, amount);
        }

        /// <summary>Монеты из точки к герою и звон — только если это герой игрока за этим компьютером.</summary>
        public static void PlayAt(Vector3 from, Unit receiver, int amount)
        {
            MatchManager match = MatchManager.Instance;
            if (match == null || receiver == null || receiver != match.LocalHero || amount <= 0)
                return;

            GameAudio.PlayGold();
            GameObject prefab = match.Config != null ? match.Config.goldDropVfx : null;
            if (prefab == null)
                return;
            GameObject go = VfxPool.Spawn(prefab, from, Quaternion.identity);
            if (go != null && go.TryGetComponent(out GoldCoinFlight flight))
                flight.Launch(receiver.transform, CoinCount(amount));
        }

        /// <summary>Чем больше золота — тем больше монет (крип ближнего боя ≈ 5, дальнего ≈ 7, герой — 12).</summary>
        public static int CoinCount(int amount) => Mathf.Clamp(Mathf.RoundToInt(amount / 7.5f), 3, 12);
    }
}
