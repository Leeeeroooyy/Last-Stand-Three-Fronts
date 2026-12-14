using System;
using LastStand.Core;
using LastStand.Economy;
using LastStand.Heroes;
using UnityEngine;

namespace LastStand.Match
{
    public enum PlayerCommandType : byte
    {
        Move = 0,
        Attack = 1,
        AttackMove = 2,
        Stop = 3,
        Hold = 4,
        Cast = 5,
        LearnAbility = 6,
        BuyItem = 7,
        SellItem = 8,
        UseItem = 9,
        Teleport = 10,
        /// <summary>Клавиша для тестирования (Slot — какая). Сервер исполняет только в редакторе и отладочных сборках.</summary>
        Cheat = 11,
        /// <summary>Настройка «Автоатака» игрока (Flag — включена). Герой ведётся там, где идёт матч, — в сети
        /// это сервер, поэтому настройка уходит туда приказом.</summary>
        SetAutoAttack = 12
    }

    /// <summary>
    /// Приказ участника матча. Только простые данные (числа, точка, строка) — такой приказ можно отправить по сети.
    /// Цель — номер юнита (Unit.Id), а не ссылка на объект.
    /// </summary>
    [Serializable]
    public struct PlayerCommand
    {
        public PlayerCommandType Type;
        public int PlayerId;
        public Vector3 Point;
        /// <summary>Номер юнита-цели (0 — без цели).</summary>
        public int TargetId;
        /// <summary>Слот способности или предмета.</summary>
        public int Slot;
        public string ItemId;
        /// <summary>Доп. флаг: для телепорта — «сразу на базу».</summary>
        public bool Flag;

        public override string ToString() =>
            $"{Type} p{PlayerId} slot {Slot} target {TargetId} point {Point}{(string.IsNullOrEmpty(ItemId) ? "" : " item " + ItemId)}{(Flag ? " flag" : "")}";
    }

    /// <summary>Куда уходят приказы: в одиночной игре и на хосте — сразу исполнителю, в сети — на сервер.</summary>
    public interface IPlayerCommandChannel
    {
        void Send(in PlayerCommand command);
    }

    /// <summary>Канал без сети: приказ исполняется в этом же процессе.</summary>
    public sealed class LocalCommandChannel : IPlayerCommandChannel
    {
        public void Send(in PlayerCommand command) => PlayerCommandExecutor.Execute(command);
    }

    /// <summary>
    /// Единственный путь, которым игрок управляет своим героем: клавиши, мышь, HUD, магазин, миникарта
    /// создают приказ здесь. Интерфейс заранее проверяет приказ по локальному состоянию (чтобы сразу показать
    /// ошибку), но окончательно его проверяет и исполняет PlayerCommandExecutor — в сети это делает сервер.
    /// </summary>
    public static class PlayerCommands
    {
        private static IPlayerCommandChannel channel = new LocalCommandChannel();

        /// <summary>Канал приказов (сетевой слой подменит его на отправку на сервер).</summary>
        public static IPlayerCommandChannel Channel
        {
            get => channel;
            set => channel = value ?? new LocalCommandChannel();
        }

        /// <summary>Приказ отправлен (для отладки и тестов).</summary>
        public static event Action<PlayerCommand> Sent;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics()
        {
            channel = new LocalCommandChannel();
            Sent = null;
        }

        private static int LocalPlayerId
        {
            get
            {
                MatchManager match = MatchManager.Instance;
                return match != null && match.LocalPlayer != null ? match.LocalPlayer.Id : 0;
            }
        }

        private static void Send(PlayerCommand command)
        {
            command.PlayerId = LocalPlayerId;
            if (command.PlayerId == 0)
                return;
            Sent?.Invoke(command);
            channel.Send(command);
        }

        public static void Move(Vector3 point) => Send(new PlayerCommand { Type = PlayerCommandType.Move, Point = point });

        public static void Attack(Unit target)
        {
            if (target != null)
                Send(new PlayerCommand { Type = PlayerCommandType.Attack, TargetId = target.Id, Point = target.Position });
        }

        public static void AttackMove(Vector3 point) => Send(new PlayerCommand { Type = PlayerCommandType.AttackMove, Point = point });
        public static void Stop() => Send(new PlayerCommand { Type = PlayerCommandType.Stop });
        public static void Hold() => Send(new PlayerCommand { Type = PlayerCommandType.Hold });

        public static void Cast(int slot, Unit target, Vector3 point) => Send(new PlayerCommand
        {
            Type = PlayerCommandType.Cast, Slot = slot, TargetId = target != null ? target.Id : 0, Point = point
        });

        public static void LearnAbility(int slot) => Send(new PlayerCommand { Type = PlayerCommandType.LearnAbility, Slot = slot });
        public static void BuyItem(string itemId) => Send(new PlayerCommand { Type = PlayerCommandType.BuyItem, ItemId = itemId });
        public static void SellItem(int slot) => Send(new PlayerCommand { Type = PlayerCommandType.SellItem, Slot = slot });
        public static void UseItem(int slot) => Send(new PlayerCommand { Type = PlayerCommandType.UseItem, Slot = slot });

        public static void Teleport(Vector3 point, bool toFountain) =>
            Send(new PlayerCommand { Type = PlayerCommandType.Teleport, Point = point, Flag = toFountain });

        /// <summary>Клавиша для тестирования (DevCheats): исполняет тот, кто ведёт матч.</summary>
        public static void Cheat(int code) => Send(new PlayerCommand { Type = PlayerCommandType.Cheat, Slot = code });

        /// <summary>Сообщить, включена ли у игрока автоатака.</summary>
        public static void SetAutoAttack(bool enabled) =>
            Send(new PlayerCommand { Type = PlayerCommandType.SetAutoAttack, Flag = enabled });
    }

    /// <summary>
    /// Исполняет приказы над героем участника. Не доверяет отправителю: проверяет, что герой его, цель существует,
    /// слот и предмет допустимы. Ошибки — через события героя (OrderError, HeroInventory.Message) и Rejected.
    /// </summary>
    public static class PlayerCommandExecutor
    {
        /// <summary>Приказ отклонён (участник и причина) — в сети сервер отправит это игроку.</summary>
        public static event Action<MatchPlayer, string> Rejected;

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStatics() => Rejected = null;

        public static bool Execute(in PlayerCommand c)
        {
            MatchManager match = MatchManager.Instance;
            MatchPlayer player = match != null ? match.PlayerById(c.PlayerId) : null;
            if (player != null && c.Type == PlayerCommandType.SetAutoAttack)
            {
                // Настройка, а не приказ герою: действует и пока герой мёртв или ещё не появился.
                player.AutoAttack = c.Flag;
                return true;
            }
            Unit hero = player != null ? player.Hero : null;
            if (hero == null)
                return false;
            if (match.Phase == MatchPhase.Ended)
                return false;

            // Герой мёртв, но по карте идёт его душа (Путь души) — движение достаётся ей.
            if (!hero.IsAlive && SoulPath.TryCommand(hero, c))
                return true;

            var controller = hero.GetComponent<HeroController>();
            switch (c.Type)
            {
                case PlayerCommandType.Move:
                    if (controller == null || !IsFinite(c.Point)) return false;
                    controller.IssueMove(c.Point);
                    return true;

                case PlayerCommandType.Attack:
                {
                    Unit target = UnitRegistry.Find(c.TargetId);
                    if (controller == null || target == null || !target.IsAlive || target.IsInvulnerable ||
                        !CombatMath.IsEnemy(hero.Team, target.Team))
                        return Reject(player, "Can't attack that");
                    controller.IssueAttack(target);
                    return true;
                }

                case PlayerCommandType.AttackMove:
                    if (controller == null || !IsFinite(c.Point)) return false;
                    controller.IssueAttackMove(c.Point);
                    return true;

                case PlayerCommandType.Stop:
                    if (controller == null) return false;
                    controller.IssueStop();
                    return true;

                case PlayerCommandType.Hold:
                    if (controller == null) return false;
                    controller.IssueHold();
                    return true;

                case PlayerCommandType.Cast:
                    if (controller == null || c.Slot < 0 || c.Slot >= LastStand.Abilities.HeroAbilities.SlotCount || !IsFinite(c.Point))
                        return false;
                    // Ошибки (нет маны, не та цель) герой сам сообщает через OrderError.
                    return controller.IssueCast(c.Slot, UnitRegistry.Find(c.TargetId), c.Point);

                case PlayerCommandType.LearnAbility:
                {
                    var progression = hero.GetComponent<HeroProgression>();
                    if (progression == null || c.Slot < 0 || c.Slot >= LastStand.Abilities.HeroAbilities.SlotCount)
                        return false;
                    return progression.TryLevelAbility(c.Slot) || Reject(player, progression.LevelAbilityError(c.Slot));
                }

                case PlayerCommandType.BuyItem:
                {
                    var inventory = hero.GetComponent<HeroInventory>();
                    ItemData item = inventory != null && inventory.Settings != null ? inventory.Settings.FindItem(c.ItemId) : null;
                    if (item == null)
                        return Reject(player, "Unknown item");
                    return inventory.TryBuy(item);
                }

                case PlayerCommandType.SellItem:
                {
                    var inventory = hero.GetComponent<HeroInventory>();
                    if (inventory == null || c.Slot < 0 || c.Slot >= HeroInventory.SlotCount) return false;
                    return inventory.TrySell(c.Slot);
                }

                case PlayerCommandType.UseItem:
                {
                    var inventory = hero.GetComponent<HeroInventory>();
                    if (inventory == null || c.Slot < 0 || c.Slot >= HeroInventory.SlotCount) return false;
                    return inventory.TryUse(c.Slot);
                }

                case PlayerCommandType.Teleport:
                {
                    var teleport = hero.GetComponent<HeroTeleport>();
                    if (teleport == null || !IsFinite(c.Point)) return false;
                    return teleport.TryBegin(c.Point, c.Flag, out string error) || Reject(player, error);
                }

                case PlayerCommandType.Cheat:
                    return LastStand.Controls.DevCheats.Apply(c.Slot, player);
            }
            return false;
        }

        private static bool Reject(MatchPlayer player, string reason)
        {
            if (!string.IsNullOrEmpty(reason))
                Rejected?.Invoke(player, reason);
            return false;
        }

        private static bool IsFinite(Vector3 v) =>
            !float.IsNaN(v.x) && !float.IsNaN(v.y) && !float.IsNaN(v.z) &&
            !float.IsInfinity(v.x) && !float.IsInfinity(v.y) && !float.IsInfinity(v.z);
    }
}
