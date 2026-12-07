using System.Net.Sockets;
using System.Text;

Console.OutputEncoding = Encoding.UTF8;

var consoleLock = new object();

const string host = "127.0.0.1";
const int port = 21000;

Console.Write("Логин: ");
var login = Console.ReadLine()?.Trim();

if (string.IsNullOrWhiteSpace(login))
{
    Print("Логин не должен быть пустым.");
    return 1;
}

var password = ReadPassword();

using var tcp = new TcpClient();

try
{
    await tcp.ConnectAsync(host, port);
}
catch (Exception ex)
{
    Print($"Не удалось подключиться: {ex.Message}");
    return 1;
}

var stream = tcp.GetStream();
using var reader = new StreamReader(stream, new UTF8Encoding(false));
using var writer = new StreamWriter(stream, new UTF8Encoding(false))
{
    AutoFlush = true,
    NewLine = "\n"
};

string? greeting;

try
{
    greeting = await reader.ReadLineAsync();
}
catch (Exception ex)
{
    Print($"Ошибка соединения: {ex.Message}");
    return 1;
}

if (greeting is null)
{
    Print("Сервер закрыл соединение сразу после подключения.");
    return 1;
}

var greetingParts = greeting.Split('\t');

if (greetingParts[0] == "BUSY")
{
    Print($"Сервер занят: {(greetingParts.Length > 1 ? greetingParts[1] : "перегружен")}");
    return 1;
}

if (greeting != "AUTH_REQUIRED")
{
    Print($"Неожиданный ответ сервера: {greeting}");
    return 1;
}

try
{
    await writer.WriteLineAsync($"AUTH\t{login}\t{password}");
}
catch (Exception ex)
{
    Print($"Ошибка отправки авторизации: {ex.Message}");
    return 1;
}

string? authReply;

try
{
    authReply = await reader.ReadLineAsync();
}
catch (Exception ex)
{
    Print($"Ошибка авторизации: {ex.Message}");
    return 1;
}

if (authReply is null)
{
    Print("Сервер закрыл соединение во время авторизации.");
    return 1;
}

var authParts = authReply.Split('\t');

if (authParts[0] == "AUTH_FAIL")
{
    Print($"Авторизация не пройдена: {(authParts.Length > 1 ? authParts[1] : "неверные данные")}");
    return 1;
}

var maxQuotes = 0;

if (authParts.Length < 2 || !int.TryParse(authParts[1], out maxQuotes))
{
    Print($"Неожиданный ответ сервера: {authReply}");
    return 1;
}

Print($"Подключено к {host}:{port}. Пользователь: {login}. Лимит: {maxQuotes} цитат.");
Print("Цитаты запрашиваются автоматически. Введите bye и Enter, чтобы отключиться.");
Print("");

using var cts = new CancellationTokenSource();
var closed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var userSaysBye = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
var receivedQuotes = 0;

var receiveTask = Task.Run(async () =>
{
    try
    {
        while (true)
        {
            var line = await reader.ReadLineAsync(cts.Token);

            if (line is null)
            {
                Print("Сервер закрыл соединение.");
                break;
            }

            var parts = line.Split('\t');

            if (parts[0] == "QUOTE" && parts.Length >= 3)
            {
                receivedQuotes++;
                Print("");
                Print($"--- Цитата {receivedQuotes}/{maxQuotes} ---");
                Print($"«{parts[1]}»");
                Print($"— {parts[2]}");
                Print("------------------------");
            }
            else if (parts[0] == "LIMIT")
            {
                Print($"Сервер: {(parts.Length > 1 ? parts[1] : "достигнут лимит цитат")}");
                break;
            }
            else if (parts[0] == "BYE")
            {
                Print("Сервер попрощался (Bye).");
                break;
            }
            else if (parts[0] == "ERROR")
            {
                Print($"Ошибка сервера: {(parts.Length > 1 ? parts[1] : "неизвестно")}");
            }
        }
    }
    catch (OperationCanceledException)
    {
    }
    catch (IOException)
    {
    }
    catch (SocketException)
    {
    }
    finally
    {
        closed.TrySetResult();
    }
});

_ = Task.Run(async () =>
{
    try
    {
        while (!cts.IsCancellationRequested && !closed.Task.IsCompleted)
        {
            await writer.WriteLineAsync("QUOTE", cts.Token);
            await Task.Delay(1400, cts.Token);
        }
    }
    catch
    {
    }
});

_ = Task.Run(() =>
{
    while (true)
    {
        var line = Console.ReadLine();

        if (line is null)
            return;

        if (line.Trim().Equals("bye", StringComparison.OrdinalIgnoreCase))
        {
            userSaysBye.TrySetResult();
            return;
        }

        if (line.Trim().Length > 0)
            Print("Для выхода введите bye.");
    }
});

await Task.WhenAny(closed.Task, userSaysBye.Task);

if (!closed.Task.IsCompleted)
{
    try
    {
        await writer.WriteLineAsync("BYE");
    }
    catch
    {
    }

    await Task.Delay(200);
}

cts.Cancel();
tcp.Close();

try
{
    await receiveTask.WaitAsync(TimeSpan.FromSeconds(2));
}
catch
{
}

Print("Соединение закрыто.");
return 0;

void Print(string message)
{
    lock (consoleLock)
        Console.WriteLine(message);
}

static string ReadPassword()
{
    Console.Write("Пароль: ");
    var buffer = new StringBuilder();

    while (true)
    {
        var key = Console.ReadKey(intercept: true);

        if (key.Key == ConsoleKey.Enter)
        {
            Console.WriteLine();
            return buffer.ToString();
        }

        if (key.Key == ConsoleKey.Backspace)
        {
            if (buffer.Length > 0)
            {
                buffer.Length--;
                Console.Write("\b \b");
            }

            continue;
        }

        if (!char.IsControl(key.KeyChar))
        {
            buffer.Append(key.KeyChar);
            Console.Write('*');
        }
    }
}
