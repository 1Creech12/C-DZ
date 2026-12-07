using System.Net.Sockets;
using System.Text;

Console.OutputEncoding = Encoding.UTF8;

const string host = "127.0.0.1";
const int port = 21000;

Console.WriteLine("Курс валют — клиент");

Console.Write("Логин: ");
var login = Console.ReadLine()?.Trim();

if (string.IsNullOrWhiteSpace(login))
{
    Console.WriteLine("Логин не должен быть пустым.");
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
    Console.WriteLine($"Не удалось подключиться: {ex.Message}");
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
    Console.WriteLine($"Ошибка соединения: {ex.Message}");
    return 1;
}

if (greeting is null)
{
    Console.WriteLine("Сервер закрыл соединение сразу после подключения.");
    return 1;
}

var greetingParts = greeting.Split('\t');

if (greetingParts[0] == "BUSY")
{
    Console.WriteLine($"Сервер занят: {(greetingParts.Length > 1 ? greetingParts[1] : "максимальная нагрузка")}");
    return 1;
}

if (greeting != "AUTH_REQUIRED")
{
    Console.WriteLine($"Неожиданный ответ сервера: {greeting}");
    return 1;
}

try
{
    await writer.WriteLineAsync($"AUTH\t{login}\t{password}");
}
catch (Exception ex)
{
    Console.WriteLine($"Ошибка отправки авторизации: {ex.Message}");
    return 1;
}

string? authReply;

try
{
    authReply = await reader.ReadLineAsync();
}
catch (Exception ex)
{
    Console.WriteLine($"Ошибка авторизации: {ex.Message}");
    return 1;
}

if (authReply is null)
{
    Console.WriteLine("Сервер закрыл соединение во время авторизации.");
    return 1;
}

var authParts = authReply.Split('\t');

if (authParts[0] == "AUTH_FAIL")
{
    Console.WriteLine($"Авторизация не пройдена: {(authParts.Length > 1 ? authParts[1] : "неверные данные")}");
    return 1;
}

if (authParts[0] == "WAIT")
{
    Console.WriteLine($"Подключение отложено: {(authParts.Length > 1 ? authParts[1] : "попробуйте позже")}");
    return 1;
}

if (authParts[0] == "BUSY")
{
    Console.WriteLine($"Сервер занят: {(authParts.Length > 1 ? authParts[1] : "максимальная нагрузка")}");
    return 1;
}

if (authParts.Length < 2 || !int.TryParse(authParts[1], out var maxRequests))
{
    Console.WriteLine($"Неожиданный ответ сервера: {authReply}");
    return 1;
}

var currencies = authParts.Length > 2 ? authParts[2].Replace(',', ' ') : "";

Console.WriteLine($"Подключено к {host}:{port}. Пользователь: {login}. Лимит запросов: {maxRequests}.");

if (currencies.Length > 0)
    Console.WriteLine($"Доступные валюты: {currencies}");

Console.WriteLine("Введите две валюты через пробел, например USD EUR. Для выхода введите bye.");
Console.WriteLine();

try
{
    while (true)
    {
        Console.Write("> ");
        var line = Console.ReadLine();

        if (line is null)
            break;

        var text = line.Trim();
        if (text.Length == 0)
            continue;

        if (text.Equals("bye", StringComparison.OrdinalIgnoreCase))
        {
            await writer.WriteLineAsync("BYE");
            var byeReply = await reader.ReadLineAsync();

            if (byeReply == "BYE")
                Console.WriteLine("Сервер попрощался (Bye).");

            break;
        }

        var pair = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (pair.Length != 2)
        {
            Console.WriteLine("Нужны две валюты через пробел, например USD EUR.");
            continue;
        }

        var from = pair[0].ToUpperInvariant();
        var to = pair[1].ToUpperInvariant();

        await writer.WriteLineAsync($"RATE\t{from}\t{to}");

        var reply = await reader.ReadLineAsync();
        if (reply is null)
        {
            Console.WriteLine("Сервер закрыл соединение.");
            break;
        }

        var parts = reply.Split('\t');

        if (parts[0] == "RATE" && parts.Length >= 6)
        {
            var used = parts[4];
            var limit = parts[5];
            Console.WriteLine($"{parts[1]} → {parts[2]} = {parts[3]}  ({used}/{limit})");

            if (int.TryParse(used, out var usedCount) &&
                int.TryParse(limit, out var limitCount) &&
                usedCount >= limitCount)
            {
                var limitReply = await reader.ReadLineAsync();

                if (limitReply is not null && limitReply.StartsWith("LIMIT\t"))
                    Console.WriteLine($"Сервер: {limitReply["LIMIT\t".Length..]}");
                else if (limitReply is not null)
                    Console.WriteLine($"Сервер: {limitReply}");

                break;
            }
        }
        else if (parts[0] == "LIMIT")
        {
            Console.WriteLine($"Сервер: {(parts.Length > 1 ? parts[1] : "достигнут лимит запросов")}");
            break;
        }
        else if (parts[0] == "ERROR")
        {
            Console.WriteLine($"Сервер: {(parts.Length > 1 ? parts[1] : "неизвестная ошибка")}");
        }
        else if (parts[0] == "BYE")
        {
            Console.WriteLine("Сервер попрощался (Bye).");
            break;
        }
        else
        {
            Console.WriteLine($"Сервер: {reply}");
        }
    }
}
catch (IOException)
{
    Console.WriteLine("Соединение потеряно.");
}
catch (SocketException)
{
    Console.WriteLine("Соединение потеряно.");
}

Console.WriteLine("Соединение закрыто.");
return 0;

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
