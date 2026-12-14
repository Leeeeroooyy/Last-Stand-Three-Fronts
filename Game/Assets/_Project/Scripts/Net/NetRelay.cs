using System;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using Unity.Networking.Transport.Relay;
using Unity.Services.Authentication;
using Unity.Services.Core;
using Unity.Services.Relay;
using Unity.Services.Relay.Models;
using UnityEngine;

namespace LastStand.Net
{
    /// <summary>
    /// Игра через интернет без проброса портов: Unity Relay пересылает трафик между хостом и игроками,
    /// друзья входят по коду комнаты. Бесплатно до лимита Unity (≈50 игроков онлайн в среднем за месяц).
    ///
    /// Всё здесь может не получиться — нет интернета, проект не привязан к Unity Cloud, исчерпан бесплатный
    /// лимит (тогда Unity блокирует сервисы проекта, а не списывает деньги, пока в Unity Dashboard нет способа
    /// оплаты). Ошибка не бросается дальше: вызывающий получает false и создаёт игру по IP, как раньше.
    /// Аргумент командной строки -norelay — сразу по IP (локальная сеть, проверки).
    /// </summary>
    public static class NetRelay
    {
        /// <summary>Сколько ждать ответа сервисов Unity, секунд (дальше — игра по IP).</summary>
        private const int TimeoutMs = 10000;
        /// <summary>Шифрованное соединение с серверами Relay.</summary>
        private const string ConnectionType = "dtls";

        private static readonly Regex CodePattern = new Regex("^[A-Za-z0-9]{6,12}$");

        /// <summary>Результат: данные Relay для транспорта, код комнаты или причина неудачи.</summary>
        public struct Result
        {
            public bool Ok;
            public RelayServerData Data;
            public string JoinCode;
            public string Error;
        }

        /// <summary>Relay выключен аргументом -norelay.</summary>
        public static bool Disabled => Array.IndexOf(Environment.GetCommandLineArgs(), "-norelay") >= 0;

        /// <summary>Похоже на код комнаты (буквы и цифры без точек), а не на IP-адрес.</summary>
        public static bool IsJoinCode(string text)
        {
            if (string.IsNullOrWhiteSpace(text))
                return false;
            text = text.Trim();
            return CodePattern.IsMatch(text) && !string.Equals(text, "localhost", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Хост: комната на maxConnections игроков (кроме хоста) и её код.</summary>
        public static async Task<Result> CreateAsync(int maxConnections)
        {
            try
            {
                string error = await SignIn();
                if (error != null)
                    return Fail(error);
                Task<Allocation> create = RelayService.Instance.CreateAllocationAsync(maxConnections);
                if (!await Within(create))
                    return Fail("Relay did not answer");
                Allocation allocation = create.Result;
                Task<string> code = RelayService.Instance.GetJoinCodeAsync(allocation.AllocationId);
                if (!await Within(code))
                    return Fail("Relay did not answer");
                Debug.Log($"[Net] Relay: комната создана, код {code.Result}, регион {allocation.Region}.");
                return new Result { Ok = true, Data = allocation.ToRelayServerData(ConnectionType), JoinCode = code.Result };
            }
            catch (Exception e)
            {
                return Fail(Describe(e));
            }
        }

        /// <summary>Игрок: войти в комнату по коду.</summary>
        public static async Task<Result> JoinAsync(string joinCode)
        {
            joinCode = joinCode.Trim().ToUpperInvariant();
            try
            {
                string error = await SignIn();
                if (error != null)
                    return Fail(error);
                Task<JoinAllocation> join = RelayService.Instance.JoinAllocationAsync(joinCode);
                if (!await Within(join))
                    return Fail("Relay did not answer");
                Debug.Log($"[Net] Relay: вход в комнату {joinCode}.");
                return new Result { Ok = true, Data = join.Result.ToRelayServerData(ConnectionType), JoinCode = joinCode };
            }
            catch (RelayServiceException e) when (e.Reason == RelayExceptionReason.JoinCodeNotFound
                                                   || e.Reason == RelayExceptionReason.InvalidRequest)
            {
                return Fail("Room not found — check the code");
            }
            catch (Exception e)
            {
                return Fail(Describe(e));
            }
        }

        /// <summary>Вход в сервисы Unity (анонимно, без регистрации). null — получилось, иначе причина.</summary>
        private static async Task<string> SignIn()
        {
            if (Disabled)
                return "Online rooms are turned off (-norelay)";
            if (UnityServices.State != ServicesInitializationState.Initialized)
            {
                Task init = UnityServices.InitializeAsync();
                if (!await Within(init))
                    return "Unity services did not answer";
                if (init.IsFaulted)
                    return Describe(init.Exception);
            }
            if (AuthenticationService.Instance.IsSignedIn)
                return null;
            Task signIn = AuthenticationService.Instance.SignInAnonymouslyAsync();
            if (!await Within(signIn))
                return "Sign-in did not answer";
            if (signIn.IsFaulted)
                return Describe(signIn.Exception);
            return null;
        }

        /// <summary>Задача закончилась вовремя (с ошибкой тоже — её достанет вызывающий).</summary>
        private static async Task<bool> Within(Task task)
        {
            Task done = await Task.WhenAny(task, Task.Delay(TimeoutMs));
            if (done != task)
                return false;
            if (task.IsFaulted && task.Exception != null)
                throw task.Exception.GetBaseException();
            return true;
        }

        private static Result Fail(string error)
        {
            Debug.LogWarning($"[Net] Relay недоступен: {error}. Игра по IP.");
            return new Result { Ok = false, Error = error };
        }

        /// <summary>Короткая причина для игрока; подробности — в лог.</summary>
        private static string Describe(Exception e)
        {
            Exception inner = e is AggregateException a && a.InnerException != null ? a.GetBaseException() : e;
            Debug.LogWarning($"[Net] Relay: {inner.GetType().Name}: {inner.Message}");
            if (inner is RequestFailedException failed)
            {
                // 429 — слишком много запросов; 403/401 — сервисы проекта заблокированы
                // (например, исчерпан бесплатный лимит без способа оплаты) или проект не привязан.
                return failed.ErrorCode switch
                {
                    CommonErrorCodes.TooManyRequests => "Online service is busy",
                    CommonErrorCodes.Forbidden => "Online rooms are not available right now",
                    CommonErrorCodes.TransportError => "No connection to the online service",
                    _ => "Online rooms are not available right now"
                };
            }
            // Не удалось запустить сервисы Unity: обычно проект не привязан к Unity Cloud или нет интернета.
            return "Online rooms are not available right now";
        }
    }
}
