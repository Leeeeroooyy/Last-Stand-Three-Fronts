using System;
using System.IO;
using System.Text;
using LastStand.Match;
using Unity.Collections;
using Unity.Netcode;
using UnityEngine;

namespace LastStand.Net
{
    /// <summary>
    /// Сетевой протокол матча: имена сообщений и их формат. Всё идёт именованными сообщениями
    /// Netcode for GameObjects (CustomMessagingManager), без NetworkObject на префабах:
    /// клиент → сервер — приказы игрока, сервер → клиенты — появление героев и снимки их положения.
    /// </summary>
    public static class NetProtocol
    {
        /// <summary>Версия протокола: клиент с другой версией не будет принят.</summary>
        public const int Version = 1;

        /// <summary>Клиент загрузил карту и готов получать мир (клиент → сервер).</summary>
        public const string Ready = "LS.Ready";
        /// <summary>Приказ игрока (клиент → сервер).</summary>
        public const string Command = "LS.Command";
        /// <summary>Появился герой игрока (сервер → клиент).</summary>
        public const string Spawn = "LS.Spawn";
        /// <summary>Положение всех героев игроков (сервер → клиенты, ~20 раз в секунду).</summary>
        public const string Snapshot = "LS.Snapshot";
        /// <summary>Приказ отклонён, текст для игрока (сервер → клиент).</summary>
        public const string Error = "LS.Error";

        // ---------- Запрос на подключение ----------

        /// <summary>Что клиент сообщает при подключении: версия, выбранный герой, имя.</summary>
        public struct JoinRequest
        {
            public int Version;
            public string HeroName;
            public string PlayerName;
        }

        public static byte[] WriteJoinRequest(in JoinRequest r)
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms, Encoding.UTF8))
            {
                w.Write(r.Version);
                w.Write(r.HeroName ?? string.Empty);
                w.Write(r.PlayerName ?? string.Empty);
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

        // ---------- Снимок положения ----------

        /// <summary>Байт на одного героя в снимке: номер, позиция, поворот, скорость по земле.</summary>
        public const int SnapshotEntrySize = 4 + 12 + 4 + 8;

        public struct HeroState
        {
            public int UnitId;
            public Vector3 Position;
            public float Yaw;
            public Vector2 FlatVelocity;
        }

        public static void Write(FastBufferWriter w, in HeroState s)
        {
            w.WriteValueSafe(s.UnitId);
            w.WriteValueSafe(s.Position);
            w.WriteValueSafe(s.Yaw);
            w.WriteValueSafe(s.FlatVelocity);
        }

        public static HeroState ReadState(FastBufferReader r)
        {
            var s = new HeroState();
            r.ReadValueSafe(out s.UnitId);
            r.ReadValueSafe(out s.Position);
            r.ReadValueSafe(out s.Yaw);
            r.ReadValueSafe(out s.FlatVelocity);
            return s;
        }

        // ---------- Буферы ----------

        /// <summary>Буфер для одного сообщения. Освобождать через using.</summary>
        public static FastBufferWriter NewWriter(int initialSize = 128, int maxSize = 4096) =>
            new FastBufferWriter(initialSize, Allocator.Temp, maxSize);
    }
}
