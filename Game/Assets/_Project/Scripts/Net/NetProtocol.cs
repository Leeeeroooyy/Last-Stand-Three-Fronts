using System;
using System.IO;
using System.Text;
using LastStand.Map;
using LastStand.Match;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace LastStand.Net
{
    /// <summary>
    /// Сетевой протокол матча: имена сообщений и их формат. Всё идёт именованными сообщениями
    /// Netcode for GameObjects (CustomMessagingManager), без NetworkObject на префабах:
    /// клиент → сервер — приказы игрока; сервер → клиенты — появление героев, события боя,
    /// снимки мира (положение, здоровье, мана) и состояние героев.
    /// </summary>
    public static class NetProtocol
    {
        /// <summary>Версия протокола: клиент с другой версией не будет принят.</summary>
        public const int Version = 9;

        /// <summary>Клиент загрузил карту и готов получать мир (клиент → сервер).</summary>
        public const string Ready = "LS.Ready";
        /// <summary>Приказ игрока (клиент → сервер).</summary>
        public const string Command = "LS.Command";
        /// <summary>Появился герой игрока (сервер → клиент).</summary>
        public const string Spawn = "LS.Spawn";
        /// <summary>Положение, здоровье и мана юнитов (сервер → клиенты, ~20 раз в секунду, частями).</summary>
        public const string Snapshot = "LS.Snapshot";
        /// <summary>Пачка событий боя за кадр (сервер → клиенты).</summary>
        public const string Events = "LS.Events";
        /// <summary>Уровни, опыт, золото, предметы героев (сервер → каждому клиенту своё, 2 раза в секунду).</summary>
        public const string HeroStates = "LS.HeroStates";
        /// <summary>Приказ отклонён, текст для игрока (сервер → клиент).</summary>
        public const string Error = "LS.Error";
        /// <summary>Состав лобби: игроки, команды, герои, начат ли матч (сервер → клиенты).</summary>
        public const string Lobby = "LS.Lobby";
        /// <summary>Просьба игрока в лобби: сменить команду или героя (клиент → сервер).</summary>
        public const string LobbyRequest = "LS.LobbyRequest";

        // ---------- Запрос на подключение ----------

        /// <summary>Что клиент сообщает при подключении: версия, выбранный герой, имя.</summary>
        public struct JoinRequest
        {
            public int Version;
            public string HeroName;
            public string PlayerName;
            /// <summary>Постоянный ключ игрока: по нему вернувшийся после обрыва получает своего героя.</summary>
            public string ReconnectKey;
        }

        public static byte[] WriteJoinRequest(in JoinRequest r)
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, Encoding.UTF8))
            {
                w.Write(r.Version);
                w.Write(r.HeroName ?? string.Empty);
                w.Write(r.PlayerName ?? string.Empty);
                w.Write(r.ReconnectKey ?? string.Empty);
            }
            return ms.ToArray();
        }

        public static bool TryReadJoinRequest(byte[] payload, out JoinRequest r)
        {
            r = default;
            if (payload == null || payload.Length < 4 || payload.Length > 512)
                return false;
            try
            {
                using var ms = new MemoryStream(payload);
                using var br = new BinaryReader(ms, Encoding.UTF8);
                r.Version = br.ReadInt32();
                r.HeroName = br.ReadString();
                r.PlayerName = br.ReadString();
                r.ReconnectKey = ms.Position < ms.Length ? br.ReadString() : string.Empty;
                return true;
            }
            catch (Exception)
            {
                return false;
            }
        }

        // ---------- Приказ ----------

        public static void Write(FastBufferWriter w, in PlayerCommand c)
        {
            w.WriteValueSafe((byte)c.Type);
            w.WriteValueSafe(c.Point);
            w.WriteValueSafe(c.TargetId);
            w.WriteValueSafe(c.Slot);
            w.WriteValueSafe(c.ItemId ?? string.Empty);
            w.WriteValueSafe(c.Flag);
        }

        public static PlayerCommand ReadCommand(FastBufferReader r)
        {
            var c = new PlayerCommand();
            r.ReadValueSafe(out byte type);
            c.Type = (PlayerCommandType)type;
            r.ReadValueSafe(out c.Point);
            r.ReadValueSafe(out c.TargetId);
            r.ReadValueSafe(out c.Slot);
            r.ReadValueSafe(out string item);
            c.ItemId = string.IsNullOrEmpty(item) ? null : item;
            r.ReadValueSafe(out c.Flag);
            return c;
        }

        // ---------- Появление героя ----------

        public struct HeroSpawn
        {
            public int PlayerId;
            public int UnitId;
            public byte Team;
            /// <summary>Это герой того, кому отправлено сообщение.</summary>
            public bool IsYou;
            public string HeroName;
            public string PlayerName;
            public Vector3 Position;
            public float Yaw;
        }

        public static void Write(FastBufferWriter w, in HeroSpawn s)
        {
            w.WriteValueSafe(s.PlayerId);
            w.WriteValueSafe(s.UnitId);
            w.WriteValueSafe(s.Team);
            w.WriteValueSafe(s.IsYou);
            w.WriteValueSafe(s.HeroName ?? string.Empty);
            w.WriteValueSafe(s.PlayerName ?? string.Empty);
            w.WriteValueSafe(s.Position);
            w.WriteValueSafe(s.Yaw);
        }

        public static HeroSpawn ReadSpawn(FastBufferReader r)
        {
            var s = new HeroSpawn();
            r.ReadValueSafe(out s.PlayerId);
            r.ReadValueSafe(out s.UnitId);
            r.ReadValueSafe(out s.Team);
            r.ReadValueSafe(out s.IsYou);
            r.ReadValueSafe(out s.HeroName);
            r.ReadValueSafe(out s.PlayerName);
            r.ReadValueSafe(out s.Position);
            r.ReadValueSafe(out s.Yaw);
            return s;
        }

        // ---------- Снимок состояния юнитов ----------

        /// <summary>Сколько юнитов кладём в одно сообщение снимка (чтобы оно поместилось в один пакет).</summary>
        public const int SnapshotUnitsPerMessage = 28;
        public const int SnapshotEntryMaxSize = 4 + 1 + 12 + 2 + 4 + 8 + 8;

        [Flags]
        public enum StateFlags : byte
        {
            None = 0,
            Alive = 1,
            Motion = 2,
            Mana = 4
        }

        /// <summary>Состояние юнита в снимке: положение (у подвижных), здоровье, мана.</summary>
        public struct UnitState
        {
            public int UnitId;
            public StateFlags Flags;
            public Vector3 Position;
            public float Yaw;
            public Vector2 FlatVelocity;
            public float Health;
            public float MaxHealth;
            public float Mana;
            public float MaxMana;

            public bool Alive => (Flags & StateFlags.Alive) != 0;
            public bool HasMotion => (Flags & StateFlags.Motion) != 0;
        }

        public static void Write(FastBufferWriter w, in UnitState s)
        {
            w.WriteValueSafe(s.UnitId);
            w.WriteValueSafe((byte)s.Flags);
            if ((s.Flags & StateFlags.Motion) != 0)
            {
                w.WriteValueSafe(s.Position);
                w.WriteValueSafe((ushort)Mathf.RoundToInt(Mathf.Repeat(s.Yaw, 360f) / 360f * 65535f));
                w.WriteValueSafe(PackSpeed(s.FlatVelocity.x));
                w.WriteValueSafe(PackSpeed(s.FlatVelocity.y));
            }
            w.WriteValueSafe(s.Health);
            w.WriteValueSafe(s.MaxHealth);
            if ((s.Flags & StateFlags.Mana) != 0)
            {
                w.WriteValueSafe(s.Mana);
                w.WriteValueSafe(s.MaxMana);
            }
        }

        public static UnitState ReadUnitState(FastBufferReader r)
        {
            var s = new UnitState();
            r.ReadValueSafe(out s.UnitId);
            r.ReadValueSafe(out byte flags);
            s.Flags = (StateFlags)flags;
            if ((s.Flags & StateFlags.Motion) != 0)
            {
                r.ReadValueSafe(out s.Position);
                r.ReadValueSafe(out ushort yaw);
                s.Yaw = yaw / 65535f * 360f;
                r.ReadValueSafe(out short vx);
                r.ReadValueSafe(out short vz);
                s.FlatVelocity = new Vector2(vx / 100f, vz / 100f);
            }
            r.ReadValueSafe(out s.Health);
            r.ReadValueSafe(out s.MaxHealth);
            if ((s.Flags & StateFlags.Mana) != 0)
            {
                r.ReadValueSafe(out s.Mana);
                r.ReadValueSafe(out s.MaxMana);
            }
            return s;
        }

        private static short PackSpeed(float v) => (short)Mathf.Clamp(Mathf.RoundToInt(v * 100f), short.MinValue, short.MaxValue);

        // ---------- События боя ----------

        public enum EventType : byte
        {
            UnitSpawn = 1,
            Despawn = 2,
            Died = 3,
            Revived = 4,
            AttackStart = 5,
            AttackCancel = 6,
            CastBegan = 7,
            Cast = 8,
            TeleportBegin = 9,
            TeleportEnd = 10,
            WeatherState = 11,
            WeatherWarning = 12,
            Lightning = 13,
            /// <summary>На юнит наложен эффект (или обновлена длительность).</summary>
            StatusApplied = 14,
            /// <summary>Эффект снят раньше срока.</summary>
            StatusRemoved = 15,
            /// <summary>Золото за добивание — только тому, кто добил: «+N» и монеты.</summary>
            GoldAward = 16,
            /// <summary>Способность лесного крипа: замах, удар, взрыв при смерти.</summary>
            NeutralAbility = 17,
            /// <summary>Душа героя дошла до святилища (Путь души): время возрождения сокращено.</summary>
            SoulShrine = 18
        }

        /// <summary>Вид юнита, который клиент должен создать сам (UnitSpawn).</summary>
        public enum SpawnKind : byte
        {
            LaneCreep = 1,
            Neutral = 2,
            /// <summary>Душа погибшего героя (Путь души); Other — номер героя.</summary>
            Soul = 3
        }

        /// <summary>
        /// Событие боя. Одна структура на все виды: какие поля значат что — см. EventType.
        /// UnitSpawn: Unit, Kind, A (ближний бой 1/дальний 0 или тип лагеря), B (номер крипа), Team, Flag (усиленный), Point, F (поворот).
        /// Despawn/Died/Revived: Unit (+ Other — убийца). AttackStart: Unit, Other (цель), F (замах). AttackCancel: Unit.
        /// CastBegan: Unit, A (слот). Cast: Unit, A (слот), B (уровень), Other (цель), Point.
        /// TeleportBegin: Unit, Point, F (длительность). TeleportEnd: Unit, Flag (долетел).
        /// WeatherState: A (сейчас), B (следующая), F (время смены). WeatherWarning: B, F. Lightning: Point, F (задержка).
        /// StatusApplied: Unit, Other (хэш id эффекта), A (номер эффекта в MatchConfig.vfxCatalog, 0 — без него),
        /// B (UnitStates), Flag (дебафф), F (длительность), Point.x (высота эффекта), Point.y (скорость, %).
        /// StatusRemoved: Unit, Other. GoldAward: Unit (герой), Point (где добит), F (сколько), Flag (true — монеты к герою, false — «+N»).
        /// NeutralAbility: Unit, A (номер способности), B (NeutralAbilities.VisualStage), Other (цель), Point.
        /// UnitSpawn вида Soul дополнительно несёт Other (номер героя).
        /// SoulShrine: Unit (герой), Other (сэкономлено, мс), Point (святилище), F (осталось до возрождения, с).
        /// </summary>
        public struct GameEvent
        {
            public EventType Type;
            public int Unit;
            public int Other;
            public byte Kind;
            public byte A;
            public byte B;
            public byte Team;
            public bool Flag;
            public Vector3 Point;
            public float F;
        }

        public static void Write(FastBufferWriter w, in GameEvent e)
        {
            w.WriteValueSafe((byte)e.Type);
            switch (e.Type)
            {
                case EventType.UnitSpawn:
                    w.WriteValueSafe(e.Unit);
                    w.WriteValueSafe(e.Kind);
                    w.WriteValueSafe(e.A);
                    w.WriteValueSafe(e.B);
                    w.WriteValueSafe(e.Team);
                    w.WriteValueSafe(e.Flag);
                    w.WriteValueSafe(e.Point);
                    w.WriteValueSafe(e.F);
                    if (e.Kind == (byte)SpawnKind.Soul)
                        w.WriteValueSafe(e.Other);
                    break;
                case EventType.Despawn:
                case EventType.Revived:
                case EventType.AttackCancel:
                    w.WriteValueSafe(e.Unit);
                    break;
                case EventType.Died:
                    w.WriteValueSafe(e.Unit);
                    w.WriteValueSafe(e.Other);
                    break;
                case EventType.AttackStart:
                    w.WriteValueSafe(e.Unit);
                    w.WriteValueSafe(e.Other);
                    w.WriteValueSafe(e.F);
                    break;
                case EventType.CastBegan:
                    w.WriteValueSafe(e.Unit);
                    w.WriteValueSafe(e.A);
                    break;
                case EventType.Cast:
                    w.WriteValueSafe(e.Unit);
                    w.WriteValueSafe(e.A);
                    w.WriteValueSafe(e.B);
                    w.WriteValueSafe(e.Other);
                    w.WriteValueSafe(e.Point);
                    break;
                case EventType.TeleportBegin:
                    w.WriteValueSafe(e.Unit);
                    w.WriteValueSafe(e.Point);
                    w.WriteValueSafe(e.F);
                    break;
                case EventType.TeleportEnd:
                    w.WriteValueSafe(e.Unit);
                    w.WriteValueSafe(e.Flag);
                    break;
                case EventType.WeatherState:
                    w.WriteValueSafe(e.A);
                    w.WriteValueSafe(e.B);
                    w.WriteValueSafe(e.F);
                    break;
                case EventType.WeatherWarning:
                    w.WriteValueSafe(e.B);
                    w.WriteValueSafe(e.F);
                    break;
                case EventType.Lightning:
                    w.WriteValueSafe(e.Point);
                    w.WriteValueSafe(e.F);
                    break;
                case EventType.StatusApplied:
                    w.WriteValueSafe(e.Unit);
                    w.WriteValueSafe(e.Other);
                    w.WriteValueSafe(e.A);
                    w.WriteValueSafe(e.B);
                    w.WriteValueSafe(e.Flag);
                    w.WriteValueSafe(e.F);
                    w.WriteValueSafe(new Vector2(e.Point.x, e.Point.y));
                    break;
                case EventType.StatusRemoved:
                    w.WriteValueSafe(e.Unit);
                    w.WriteValueSafe(e.Other);
                    break;
                case EventType.GoldAward:
                    w.WriteValueSafe(e.Unit);
                    w.WriteValueSafe(e.Point);
                    w.WriteValueSafe(e.F);
                    w.WriteValueSafe(e.Flag);
                    break;
                case EventType.NeutralAbility:
                    w.WriteValueSafe(e.Unit);
                    w.WriteValueSafe(e.A);
                    w.WriteValueSafe(e.B);
                    w.WriteValueSafe(e.Other);
                    w.WriteValueSafe(e.Point);
                    break;
                case EventType.SoulShrine:
                    w.WriteValueSafe(e.Unit);
                    w.WriteValueSafe(e.Other);
                    w.WriteValueSafe(e.Point);
                    w.WriteValueSafe(e.F);
                    break;
            }
        }

        public static GameEvent ReadEvent(FastBufferReader r)
        {
            var e = new GameEvent();
            r.ReadValueSafe(out byte type);
            e.Type = (EventType)type;
            switch (e.Type)
            {
                case EventType.UnitSpawn:
                    r.ReadValueSafe(out e.Unit);
                    r.ReadValueSafe(out e.Kind);
                    r.ReadValueSafe(out e.A);
                    r.ReadValueSafe(out e.B);
                    r.ReadValueSafe(out e.Team);
                    r.ReadValueSafe(out e.Flag);
                    r.ReadValueSafe(out e.Point);
                    r.ReadValueSafe(out e.F);
                    if (e.Kind == (byte)SpawnKind.Soul)
                        r.ReadValueSafe(out e.Other);
                    break;
                case EventType.Despawn:
                case EventType.Revived:
                case EventType.AttackCancel:
                    r.ReadValueSafe(out e.Unit);
                    break;
                case EventType.Died:
                    r.ReadValueSafe(out e.Unit);
                    r.ReadValueSafe(out e.Other);
                    break;
                case EventType.AttackStart:
                    r.ReadValueSafe(out e.Unit);
                    r.ReadValueSafe(out e.Other);
                    r.ReadValueSafe(out e.F);
                    break;
                case EventType.CastBegan:
                    r.ReadValueSafe(out e.Unit);
                    r.ReadValueSafe(out e.A);
                    break;
                case EventType.Cast:
                    r.ReadValueSafe(out e.Unit);
                    r.ReadValueSafe(out e.A);
                    r.ReadValueSafe(out e.B);
                    r.ReadValueSafe(out e.Other);
                    r.ReadValueSafe(out e.Point);
                    break;
                case EventType.TeleportBegin:
                    r.ReadValueSafe(out e.Unit);
                    r.ReadValueSafe(out e.Point);
                    r.ReadValueSafe(out e.F);
                    break;
                case EventType.TeleportEnd:
                    r.ReadValueSafe(out e.Unit);
                    r.ReadValueSafe(out e.Flag);
                    break;
                case EventType.WeatherState:
                    r.ReadValueSafe(out e.A);
                    r.ReadValueSafe(out e.B);
                    r.ReadValueSafe(out e.F);
                    break;
                case EventType.WeatherWarning:
                    r.ReadValueSafe(out e.B);
                    r.ReadValueSafe(out e.F);
                    break;
                case EventType.Lightning:
                    r.ReadValueSafe(out e.Point);
                    r.ReadValueSafe(out e.F);
                    break;
                case EventType.StatusApplied:
                {
                    r.ReadValueSafe(out e.Unit);
                    r.ReadValueSafe(out e.Other);
                    r.ReadValueSafe(out e.A);
                    r.ReadValueSafe(out e.B);
                    r.ReadValueSafe(out e.Flag);
                    r.ReadValueSafe(out e.F);
                    r.ReadValueSafe(out Vector2 extra);
                    e.Point = new Vector3(extra.x, extra.y, 0f);
                    break;
                }
                case EventType.StatusRemoved:
                    r.ReadValueSafe(out e.Unit);
                    r.ReadValueSafe(out e.Other);
                    break;
                case EventType.GoldAward:
                    r.ReadValueSafe(out e.Unit);
                    r.ReadValueSafe(out e.Point);
                    r.ReadValueSafe(out e.F);
                    r.ReadValueSafe(out e.Flag);
                    break;
                case EventType.NeutralAbility:
                    r.ReadValueSafe(out e.Unit);
                    r.ReadValueSafe(out e.A);
                    r.ReadValueSafe(out e.B);
                    r.ReadValueSafe(out e.Other);
                    r.ReadValueSafe(out e.Point);
                    break;
                case EventType.SoulShrine:
                    r.ReadValueSafe(out e.Unit);
                    r.ReadValueSafe(out e.Other);
                    r.ReadValueSafe(out e.Point);
                    r.ReadValueSafe(out e.F);
                    break;
                default:
                    throw new InvalidDataException($"Unknown event type {type}");
            }
            return e;
        }

        // ---------- Состояние героя (каждому игроку — своё) ----------

        public const int AbilitySlots = 4;
        public const int ItemSlots = 6;

        /// <summary>Уровень, опыт, золото, способности, предметы и свитки героя. Золото — только владельцу.</summary>
        public sealed class HeroState
        {
            public int UnitId;
            public byte Level;
            public float Xp;
            /// <summary>-1 — золото не передаётся (чужой герой).</summary>
            public int Gold;
            public byte SkillPoints;
            public readonly byte[] AbilityLevels = new byte[AbilitySlots];
            public readonly float[] CooldownRemaining = new float[AbilitySlots];
            public readonly float[] CooldownTotal = new float[AbilitySlots];
            public readonly string[] Items = new string[ItemSlots];
            public readonly int[] Charges = new int[ItemSlots];
            public byte TeleportCharges;
            public float TeleportCooldown;
        }

        public static void Write(FastBufferWriter w, HeroState s)
        {
            w.WriteValueSafe(s.UnitId);
            w.WriteValueSafe(s.Level);
            w.WriteValueSafe(s.Xp);
            w.WriteValueSafe(s.Gold);
            w.WriteValueSafe(s.SkillPoints);
            for (int i = 0; i < AbilitySlots; i++)
            {
                w.WriteValueSafe(s.AbilityLevels[i]);
                w.WriteValueSafe(s.CooldownRemaining[i]);
                w.WriteValueSafe(s.CooldownTotal[i]);
            }
            for (int i = 0; i < ItemSlots; i++)
            {
                w.WriteValueSafe(s.Items[i] ?? string.Empty);
                w.WriteValueSafe((byte)Mathf.Clamp(s.Charges[i], 0, 255));
            }
            w.WriteValueSafe(s.TeleportCharges);
            w.WriteValueSafe(s.TeleportCooldown);
        }

        public static void Read(FastBufferReader r, HeroState s)
        {
            r.ReadValueSafe(out s.UnitId);
            r.ReadValueSafe(out s.Level);
            r.ReadValueSafe(out s.Xp);
            r.ReadValueSafe(out s.Gold);
            r.ReadValueSafe(out s.SkillPoints);
            for (int i = 0; i < AbilitySlots; i++)
            {
                r.ReadValueSafe(out byte level);
                r.ReadValueSafe(out float remaining);
                r.ReadValueSafe(out float total);
                s.AbilityLevels[i] = level;
                s.CooldownRemaining[i] = remaining;
                s.CooldownTotal[i] = total;
            }
            for (int i = 0; i < ItemSlots; i++)
            {
                r.ReadValueSafe(out string item);
                r.ReadValueSafe(out byte charges);
                s.Items[i] = item;
                s.Charges[i] = charges;
            }
            r.ReadValueSafe(out s.TeleportCharges);
            r.ReadValueSafe(out s.TeleportCooldown);
        }

        // ---------- Лобби ----------

        /// <summary>Этап сетевой игры до матча.</summary>
        public enum LobbyPhase : byte
        {
            /// <summary>Сбор игроков: команды, «Готов».</summary>
            Lobby = 0,
            /// <summary>Хост начал игру: все выбирают героев.</summary>
            Picking = 1,
            /// <summary>Герои выбраны, матч идёт (новые игроки выбирают героя и сразу входят).</summary>
            Started = 2
        }

        /// <summary>Игрок в лобби.</summary>
        public struct LobbyEntry
        {
            public int PlayerId;
            /// <summary>Номер подключения: по нему клиент находит себя (после переподключения номер игрока прежний, а подключения — новый).</summary>
            public ulong ClientId;
            public TeamSide Team;
            public string Name;
            /// <summary>Выбранный герой (пусто — ещё не выбран).</summary>
            public string HeroName;
            /// <summary>Нажал «Готов» (хост готов всегда).</summary>
            public bool Ready;
            /// <summary>Подтвердил героя на этапе выбора.</summary>
            public bool Locked;
        }

        public enum LobbyRequestKind : byte
        {
            SetTeam = 1,
            SetReady = 2,
            LockHero = 3
        }

        /// <param name="fillWithBots">Хост включил ботов на пустые места.</param>
        /// <param name="botDifficulty">Сложность ботов (LastStand.Bots.BotDifficulty).</param>
        public static void WriteLobby(FastBufferWriter w, LobbyPhase phase, bool fillWithBots, byte botDifficulty,
            System.Collections.Generic.List<LobbyEntry> entries)
        {
            w.WriteValueSafe((byte)phase);
            w.WriteValueSafe(fillWithBots);
            w.WriteValueSafe(botDifficulty);
            int count = Mathf.Min(entries.Count, byte.MaxValue);
            w.WriteValueSafe((byte)count);
            for (int i = 0; i < count; i++)
            {
                LobbyEntry e = entries[i];
                w.WriteValueSafe(e.PlayerId);
                w.WriteValueSafe(e.ClientId);
                w.WriteValueSafe((byte)e.Team);
                w.WriteValueSafe(e.Name ?? string.Empty);
                w.WriteValueSafe(e.HeroName ?? string.Empty);
                w.WriteValueSafe(e.Ready);
                w.WriteValueSafe(e.Locked);
            }
        }

        public static void ReadLobby(FastBufferReader r, out LobbyPhase phase, out bool fillWithBots, out byte botDifficulty,
            System.Collections.Generic.List<LobbyEntry> entries)
        {
            entries.Clear();
            r.ReadValueSafe(out byte phaseByte);
            phase = (LobbyPhase)phaseByte;
            r.ReadValueSafe(out fillWithBots);
            r.ReadValueSafe(out botDifficulty);
            r.ReadValueSafe(out byte count);
            for (int i = 0; i < count; i++)
            {
                var e = new LobbyEntry();
                r.ReadValueSafe(out e.PlayerId);
                r.ReadValueSafe(out e.ClientId);
                r.ReadValueSafe(out byte team);
                e.Team = (TeamSide)team;
                r.ReadValueSafe(out e.Name);
                r.ReadValueSafe(out e.HeroName);
                r.ReadValueSafe(out e.Ready);
                r.ReadValueSafe(out e.Locked);
                entries.Add(e);
            }
        }

        // ---------- Буферы ----------

        /// <summary>Буфер для одного сообщения. Освобождать через using.</summary>
        public static FastBufferWriter NewWriter(int initialSize = 128, int maxSize = 4096) =>
            new FastBufferWriter(initialSize, Allocator.Temp, maxSize);
    }
}
