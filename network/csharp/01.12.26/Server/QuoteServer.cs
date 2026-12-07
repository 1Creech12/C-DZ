using System.Net;
using System.Net.Sockets;
using System.Text;

public sealed class QuoteServer : IAsyncDisposable
{
    private static readonly object ConsoleLock = new();

    private readonly object sync = new();
    private readonly List<TcpClient> clients = new();
    private readonly List<Task> clientTasks = new();
    private readonly List<Quote> quotes = QuoteCatalog.Default.ToList();
    private readonly Dictionary<string, string> users =
        new(StringComparer.OrdinalIgnoreCase)
        {
            ["student"] = "12345",
            ["admin"] = "admin"
        };

    private readonly int maxClients;
    private readonly int maxQuotes;

    private TcpListener? listener;
    private CancellationTokenSource? cts;
    private Task? acceptTask;
    private int activeClients;
    private int nextSessionId;

    public QuoteServer(int maxClients, int maxQuotes)
    {
        if (maxClients < 1)
            throw new ArgumentOutOfRangeException(nameof(maxClients));
        if (maxQuotes < 1)
            throw new ArgumentOutOfRangeException(nameof(maxQuotes));

        this.maxClients = maxClients;
        this.maxQuotes = maxQuotes;
    }

    public IReadOnlyList<Quote> Quotes => quotes;

    public IReadOnlyDictionary<string, string> Users => users;

    public void Start(int port)
    {
        lock (sync)
        {
            if (listener is not null)
                throw new InvalidOperationException("Сервер уже запущен.");

            listener = new TcpListener(IPAddress.Any, port);
            listener.Start();
            cts = new CancellationTokenSource();
            acceptTask = Task.Run(() => AcceptLoopAsync(cts.Token));
        }

        Log($"Сервер запущен на порту {port}. Максимум клиентов: {maxClients}, " +
            $"цитат на клиента: {maxQuotes}.");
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

        currentCts!.Cancel();
        currentListener.Stop();

        foreach (var client in currentClients)
            CloseQuietly(client);

        await IgnoreErrorsAsync(currentAcceptTask);
        await IgnoreErrorsAsync(Task.WhenAll(currentClientTasks));

        currentCts.Dispose();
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
                "BUSY\tСервер перегружен: достигнут лимит подключений. " +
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
            $"достигнут лимит клиентов ({maxClients}).");
    }

    private async Task HandleClientAsync(TcpClient tcp, string address, CancellationToken ct)
    {
        var sessionId = Interlocked.Increment(ref nextSessionId);
        var connectedAt = DateTime.Now;
        var receivedQuotes = new List<Quote>();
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

            if (!users.TryGetValue(login, out var expectedPassword) ||
                !string.Equals(expectedPassword, password, StringComparison.Ordinal))
            {
                await writer.WriteLineAsync("AUTH_FAIL\tНеверный логин или пароль.", ct);
                reason = "неверный логин или пароль";
                Log($"Клиент #{sessionId} ({address}) не авторизован: неверный логин или пароль. " +
                    "Соединение закрыто.");
                return;
            }

            await writer.WriteLineAsync($"AUTH_OK\t{maxQuotes}", ct);
            Log($"Клиент #{sessionId} {login} ({address}) авторизован в {DateTime.Now:HH:mm:ss}. " +
                $"Разрешено цитат: {maxQuotes}.");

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

                if (request.Equals("QUOTE", StringComparison.OrdinalIgnoreCase))
                {
                    var quote = quotes[Random.Shared.Next(quotes.Count)];
                    receivedQuotes.Add(quote);

                    await writer.WriteLineAsync($"QUOTE\t{quote.Text}\t{quote.Author}", ct);
                    Log($"Клиент #{sessionId} {login} получил цитату " +
                        $"({receivedQuotes.Count}/{maxQuotes}): {quote}");

                    if (receivedQuotes.Count >= maxQuotes)
                    {
                        await writer.WriteLineAsync(
                            $"LIMIT\tДостигнут лимит {maxQuotes} цитат. Соединение закрывается.", ct);
                        reason = "достигнут лимит цитат";
                        Log($"Клиент #{sessionId} {login}: достигнут лимит {maxQuotes} цитат, " +
                            "соединение закрывается.");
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
                    await writer.WriteLineAsync($"ERROR\tНеизвестная команда: {request}", ct);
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

            var quoteText = receivedQuotes.Count == 0
                ? "нет"
                : string.Join(" | ", receivedQuotes);

            Log($"Клиент #{sessionId} {login} ({address}) отключился в {disconnectedAt:HH:mm:ss}. " +
                $"Получено цитат: {receivedQuotes.Count}. Набор цитат: {quoteText}. " +
                $"Причина: {reason}.");

            CloseQuietly(tcp);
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
public sealed record Quote(string Text, string Author)
{
    public override string ToString() => $"«{Text}» — {Author}";
}

public static class QuoteCatalog
{
    public static IReadOnlyList<Quote> Default { get; } = new Quote[]
    {
        new("Мы то, что мы делаем постоянно. Совершенство — не действие, а привычка.", "Аристотель"),
        new("Знание — сила.", "Фрэнсис Бэкон"),
        new("Единственный способ делать великую работу — любить то, что делаешь.", "Стив Джобс"),
        new("Жизнь — как езда на велосипеде. Чтобы сохранить равновесие, нужно двигаться.", "Альберт Эйнштейн"),
        new("Сложнее всего начать действовать, всё остальное зависит только от упорства.", "Амелия Эрхарт"),
        new("Не бойся медленно идти, бойся стоять на месте.", "Китайская пословица"),
        new("Успех — это способность идти от неудачи к неудаче, не теряя энтузиазма.", "Уинстон Черчилль"),
        new("Лучшее время посадить дерево было двадцать лет назад. Следующее лучшее — сегодня.", "Китайская пословица"),
        new("Программы должны писаться для людей, чтобы их могли читать, и лишь между прочим — чтобы их мог исполнять компьютер.", "Алан Перлис"),
        new("Простота — необходимое условие прекрасного.", "Лев Толстой")
    };
}
