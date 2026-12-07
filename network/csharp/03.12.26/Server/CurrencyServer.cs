using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;

public sealed class CurrencyServer : IAsyncDisposable
{
    public const int CooldownSeconds = 60;

    private static readonly object ConsoleLock = new();

    private readonly object sync = new();
    private readonly List<TcpClient> clients = new();
    private readonly List<Task> clientTasks = new();
    private readonly Dictionary<string, string> users =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["student"] = "12345",
            ["admin"] = "admin"
        };
    private readonly Dictionary<string, DateTime> blockedUntil =
        new(StringComparer.OrdinalIgnoreCase);

    private int maxClients;
    private int maxRequests;
    private int activeClients;
    private int nextSessionId;

    private TcpListener? listener;
    private CancellationTokenSource? cts;
    private Task? acceptTask;

    public CurrencyServer(int maxClients, int maxRequests)
    {
        if (maxClients < 1)
            throw new ArgumentOutOfRangeException(nameof(maxClients));
        if (maxRequests < 1)
            throw new ArgumentOutOfRangeException(nameof(maxRequests));

        this.maxClients = maxClients;
        this.maxRequests = maxRequests;
    }

    public int MaxClients
    {
        get { lock (sync) return maxClients; }
    }

    public int MaxRequests
    {
        get { lock (sync) return maxRequests; }
    }

    public int ActiveClients
    {
        get { lock (sync) return activeClients; }
    }

    public IReadOnlyList<string> Currencies => CurrencyRates.Codes;

    public void SetMaxClients(int value)
    {
        if (value < 1)
            throw new ArgumentOutOfRangeException(nameof(value));

        lock (sync)
            maxClients = value;
    }

    public void SetMaxRequests(int value)
    {
        if (value < 1)
            throw new ArgumentOutOfRangeException(nameof(value));

        lock (sync)
            maxRequests = value;
    }

    public bool AddUser(string login, string password)
    {
        if (string.IsNullOrWhiteSpace(login) || login.Contains(' ') || login.Contains('\t'))
            return false;
        if (string.IsNullOrWhiteSpace(password) || password.Contains('\t'))
            return false;

        lock (sync)
            return users.TryAdd(login, password);
    }

    public bool RemoveUser(string login)
    {
        lock (sync)
            return users.Remove(login);
    }

    public IReadOnlyDictionary<string, string> GetUsers()
    {
        lock (sync)
            return new Dictionary<string, string>(users, StringComparer.OrdinalIgnoreCase);
    }

    public void Start(int port)
    {
        var newListener = new TcpListener(IPAddress.Any, port);
        newListener.Start();

        lock (sync)
        {
            if (listener is not null)
            {
                newListener.Stop();
                throw new InvalidOperationException("Сервер уже запущен.");
            }

            listener = newListener;
            cts = new CancellationTokenSource();
            acceptTask = Task.Run(() => AcceptLoopAsync(cts.Token));
        }

        Log($"Сервер запущен на порту {port}. Максимум клиентов: {MaxClients}, " +
            $"запросов на клиента: {MaxRequests}, пауза после лимита: {CooldownSeconds} сек.");
    }

    public async Task StopAsync()
    {
        TcpListener? currentListener;
        CancellationTokenSource? currentCts;
        Task? currentAcceptTask;
        List<TcpClient> currentClients;
        List<Task> currentClientTasks;

        lock (sync)
        {
            currentListener = listener;
            currentCts = cts;
            currentAcceptTask = acceptTask;
            currentClients = clients.ToList();
            currentClientTasks = clientTasks.ToList();

            listener = null;
            cts = null;
            acceptTask = null;
            clients.Clear();
            clientTasks.Clear();
        }

        if (currentListener is null)
            return;

        currentCts?.Cancel();
        currentListener.Stop();

        foreach (var client in currentClients)
            CloseQuietly(client);

        await IgnoreErrorsAsync(currentAcceptTask);
        await IgnoreErrorsAsync(Task.WhenAll(currentClientTasks));

        currentCts?.Dispose();
        Log("Сервер остановлен.");
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;

            try
            {
                client = await listener!.AcceptTcpClientAsync(ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException) when (ct.IsCancellationRequested)
            {
                break;
            }

            var address = GetAddress(client);
            bool allowed;

            lock (sync)
            {
                allowed = activeClients < maxClients;
                if (allowed)
                {
                    activeClients++;
                    clients.Add(client);
                }
            }

            if (!allowed)
            {
                _ = RejectBusyAsync(client, address, ct);
                continue;
            }

            var task = HandleClientAsync(client, address, ct);

            lock (sync)
            {
                clientTasks.RemoveAll(t => t.IsCompleted);
                clientTasks.Add(task);
            }
        }
    }

    private async Task RejectBusyAsync(TcpClient tcp, string address, CancellationToken ct)
    {
        try
        {
            tcp.NoDelay = true;
            var stream = tcp.GetStream();
            using var writer = new StreamWriter(stream, new UTF8Encoding(false))
            {
                AutoFlush = true,
                NewLine = "\n"
            };

            await writer.WriteLineAsync(
                $"BUSY\tСервер под максимальной нагрузкой ({MaxClients} подключений). " +
                "Попробуйте подключиться через некоторое время.", ct);
        }
        catch
        {
        }
        finally
        {
            CloseQuietly(tcp);
        }

        Log($"Отклонено подключение {address} в {DateTime.Now:HH:mm:ss}: " +
            $"достигнут лимит клиентов ({MaxClients}).");
    }

    private async Task HandleClientAsync(TcpClient tcp, string address, CancellationToken ct)
    {
        var sessionId = Interlocked.Increment(ref nextSessionId);
        var connectedAt = DateTime.Now;
        var requests = new List<string>();
        var login = "—";
        var reason = "соединение закрыто";

        try
        {
            tcp.NoDelay = true;
            var stream = tcp.GetStream();
            using var reader = new StreamReader(stream, new UTF8Encoding(false));
            using var writer = new StreamWriter(stream, new UTF8Encoding(false))
            {
                AutoFlush = true,
                NewLine = "\n"
            };

            Log($"Клиент #{sessionId} ({address}) подключился в {connectedAt:HH:mm:ss}. " +
                "Ожидание авторизации.");

            await writer.WriteLineAsync("AUTH_REQUIRED", ct);

            var authLine = await reader.ReadLineAsync(ct);
            if (authLine is null)
            {
                reason = "клиент закрыл соединение до авторизации";
                return;
            }

            var authParts = authLine.Split('\t');
            if (authParts.Length < 3 || authParts[0] != "AUTH")
            {
                await writer.WriteLineAsync("AUTH_FAIL\tНекорректный формат авторизации.", ct);
                reason = "некорректный формат авторизации";
                return;
            }

            login = authParts[1];
            var password = authParts[2];

            string? expectedPassword;
            lock (sync)
                users.TryGetValue(login, out expectedPassword);

            if (expectedPassword is null ||
                !string.Equals(expectedPassword, password, StringComparison.Ordinal))
            {
                await writer.WriteLineAsync("AUTH_FAIL\tНеверный логин или пароль.", ct);
                reason = "неверный логин или пароль";
                Log($"Клиент #{sessionId} ({address}) не авторизован: неверный логин или пароль. " +
                    "Соединение закрыто.");
                return;
            }

            var waitSeconds = GetWaitSeconds(login);
            if (waitSeconds > 0)
            {
                await writer.WriteLineAsync(
                    $"WAIT\tЛимит запросов исчерпан. Следующая сессия возможна через {waitSeconds} сек.", ct);
                reason = "лимит запросов, ожидание";
                Log($"Клиент #{sessionId} {login} ({address}) не допущен: лимит запросов, " +
                    $"повтор через {waitSeconds} сек.");
                return;
            }

            var limit = MaxRequests;
            await writer.WriteLineAsync(
                $"AUTH_OK\t{limit}\t{string.Join(',', CurrencyRates.Codes)}", ct);

            Log($"Клиент #{sessionId} {login} ({address}) авторизован в {DateTime.Now:HH:mm:ss}. " +
                $"Разрешено запросов: {limit}.");

            while (!ct.IsCancellationRequested)
            {
                var request = await reader.ReadLineAsync(ct);
                if (request is null)
                {
                    reason = "клиент закрыл соединение";
                    break;
                }

                request = request.Trim();
                if (request.Length == 0)
                    continue;

                var parts = request.Split('\t');

                if (parts.Length == 3 && parts[0].Equals("RATE", StringComparison.OrdinalIgnoreCase))
                {
                    var from = parts[1].Trim().ToUpperInvariant();
                    var to = parts[2].Trim().ToUpperInvariant();

                    if (!CurrencyRates.TryGetRate(from, to, out var rate))
                    {
                        await writer.WriteLineAsync(
                            $"ERROR\tНеизвестная валюта. Доступны: {string.Join(", ", CurrencyRates.Codes)}", ct);
                        continue;
                    }

                    var text = rate.ToString("0.####", CultureInfo.InvariantCulture);
                    requests.Add($"{from}→{to} = {text}");

                    limit = MaxRequests;
                    var used = requests.Count;

                    await writer.WriteLineAsync($"RATE\t{from}\t{to}\t{text}\t{used}\t{limit}", ct);
                    Log($"Клиент #{sessionId} {login}: {from} → {to} = {text} ({used}/{limit})");

                    if (used >= limit)
                    {
                        await writer.WriteLineAsync(
                            $"LIMIT\tДостигнут лимит {limit} запросов. Соединение закрывается. " +
                            $"Следующая сессия возможна через {CooldownSeconds} сек.", ct);

                        lock (sync)
                            blockedUntil[login] = DateTime.UtcNow.AddSeconds(CooldownSeconds);

                        reason = "достигнут лимит запросов";
                        Log($"Клиент #{sessionId} {login}: достигнут лимит {limit} запросов, " +
                            $"соединение закрывается. Повтор через {CooldownSeconds} сек.");
                        break;
                    }
                }
                else if (request.Equals("BYE", StringComparison.OrdinalIgnoreCase))
                {
                    await writer.WriteLineAsync("BYE", ct);
                    reason = "клиент попрощался (Bye)";
                    Log($"Клиент #{sessionId} {login} попрощался (Bye).");
                    break;
                }
                else
                {
                    await writer.WriteLineAsync(
                        "ERROR\tНеизвестная команда. Используйте: RATE <валюта> <валюта> или BYE", ct);
                }
            }
        }
        catch (OperationCanceledException)
        {
            reason = "сервер остановлен";
        }
        catch (IOException)
        {
            reason = "обрыв соединения";
        }
        catch (SocketException)
        {
            reason = "обрыв соединения";
        }
        catch (ObjectDisposedException)
        {
            reason = "сервер остановлен";
        }
        finally
        {
            var disconnectedAt = DateTime.Now;

            lock (sync)
            {
                activeClients--;
                clients.Remove(tcp);
            }

            var rateText = requests.Count == 0
                ? "нет"
                : string.Join(" | ", requests);

            Log($"Клиент #{sessionId} {login} ({address}) отключился в {disconnectedAt:HH:mm:ss}. " +
                $"Запросов: {requests.Count}. Курсы: {rateText}. Причина: {reason}.");

            CloseQuietly(tcp);
        }
    }

    private int GetWaitSeconds(string login)
    {
        lock (sync)
        {
            if (!blockedUntil.TryGetValue(login, out var until))
                return 0;

            var left = (int)Math.Ceiling((until - DateTime.UtcNow).TotalSeconds);
            if (left > 0)
                return left;

            blockedUntil.Remove(login);
            return 0;
        }
    }

    private static string GetAddress(TcpClient client)
    {
        try
        {
            return (client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "?";
        }
        catch
        {
            return "?";
        }
    }

    private static void CloseQuietly(TcpClient client)
    {
        try
        {
            client.Close();
        }
        catch
        {
        }
    }

    private static async Task IgnoreErrorsAsync(Task? task)
    {
        if (task is null)
            return;

        try
        {
            await task;
        }
        catch
        {
        }
    }

    private static void Log(string message)
    {
        lock (ConsoleLock)
            Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {message}");
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}

public static class CurrencyRates
{
    private static readonly Dictionary<string, decimal> rates =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["USD"] = 1m,
            ["EUR"] = 0.92m,
            ["GBP"] = 0.79m,
            ["RUB"] = 90.5m,
            ["CNY"] = 7.25m,
            ["JPY"] = 150m,
            ["KZT"] = 470m,
            ["TRY"] = 34.2m,
            ["BYN"] = 3.27m
        };

    public static IReadOnlyList<string> Codes { get; } = rates.Keys.ToArray();

    public static bool TryGetRate(string from, string to, out decimal rate)
    {
        rate = 0;

        if (!rates.TryGetValue(from, out var fromRate))
            return false;
        if (!rates.TryGetValue(to, out var toRate))
            return false;

        rate = Math.Round(toRate / fromRate, 4, MidpointRounding.AwayFromZero);
        return true;
    }
}
