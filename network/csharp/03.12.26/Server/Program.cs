using System.Text;

Console.OutputEncoding = Encoding.UTF8;

const int port = 21000;
const int maxClients = 3;
const int maxRequests = 5;

await using var server = new CurrencyServer(maxClients, maxRequests);

Console.WriteLine("Курс валют — сервер");
Console.WriteLine($"Порт: {port}");
Console.WriteLine($"Максимум клиентов: {server.MaxClients}");
Console.WriteLine($"Запросов на клиента: {server.MaxRequests}");
Console.WriteLine($"Пауза после лимита: {CurrencyServer.CooldownSeconds} сек.");
Console.WriteLine("Демо-доступ:");
foreach (var user in server.GetUsers())
    Console.WriteLine($"  {user.Key} / {user.Value}");

Console.WriteLine();
Console.WriteLine($"Доступные валюты: {string.Join(", ", server.Currencies)}");
Console.WriteLine();

try
{
    server.Start(port);
}
catch (Exception ex)
{
    Console.WriteLine($"Не удалось запустить сервер: {ex.Message}");
    return 1;
}

Console.WriteLine("Команды сервера: help, status, clients <n>, requests <n>, adduser <логин> <пароль>, deluser <логин>, users, stop.");
Console.WriteLine();

var stopRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stopRequested.TrySetResult();
};

_ = Task.Run(() =>
{
    while (true)
    {
        var line = Console.ReadLine();
        if (line is null)
            return;

        var text = line.Trim();
        if (text.Length == 0)
            continue;

        var parts = text.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var command = parts[0].ToLowerInvariant();

        switch (command)
        {
            case "stop":
            case "exit":
                stopRequested.TrySetResult();
                return;

            case "help":
                PrintHelp();
                break;

            case "status":
                Console.WriteLine($"Порт: {port}; клиентов: {server.ActiveClients}/{server.MaxClients}; " +
                                  $"запросов на клиента: {server.MaxRequests}; пауза: {CurrencyServer.CooldownSeconds} сек.");
                break;

            case "clients":
                if (parts.Length == 2 && int.TryParse(parts[1], out var newMaxClients) && newMaxClients > 0)
                {
                    server.SetMaxClients(newMaxClients);
                    Console.WriteLine($"Лимит клиентов: {newMaxClients}.");
                }
                else
                {
                    Console.WriteLine("Использование: clients <число больше нуля>");
                }

                break;

            case "requests":
                if (parts.Length == 2 && int.TryParse(parts[1], out var newMaxRequests) && newMaxRequests > 0)
                {
                    server.SetMaxRequests(newMaxRequests);
                    Console.WriteLine($"Лимит запросов на клиента: {newMaxRequests}.");
                }
                else
                {
                    Console.WriteLine("Использование: requests <число больше нуля>");
                }

                break;

            case "adduser":
                if (parts.Length == 3)
                {
                    if (server.AddUser(parts[1], parts[2]))
                        Console.WriteLine($"Пользователь {parts[1]} добавлен.");
                    else
                        Console.WriteLine("Такой пользователь уже есть или данные неверны.");
                }
                else
                {
                    Console.WriteLine("Использование: adduser <логин> <пароль>");
                }

                break;

            case "deluser":
                if (parts.Length == 2)
                {
                    if (server.RemoveUser(parts[1]))
                        Console.WriteLine($"Пользователь {parts[1]} удалён.");
                    else
                        Console.WriteLine("Такого пользователя нет.");
                }
                else
                {
                    Console.WriteLine("Использование: deluser <логин>");
                }

                break;

            case "users":
                foreach (var user in server.GetUsers())
                    Console.WriteLine($"  {user.Key} / {user.Value}");
                break;

            default:
                Console.WriteLine("Неизвестная команда. Введите help.");
                break;
        }
    }
});

await stopRequested.Task;
await server.StopAsync();
Console.WriteLine("Сервер завершил работу.");
return 0;

static void PrintHelp()
{
    Console.WriteLine("Команды сервера:");
    Console.WriteLine("  status                        текущие настройки и число клиентов");
    Console.WriteLine("  clients <n>                   лимит одновременных подключений");
    Console.WriteLine("  requests <n>                  лимит запросов одному клиенту");
    Console.WriteLine("  adduser <логин> <пароль>      добавить пользователя");
    Console.WriteLine("  deluser <логин>               удалить пользователя");
    Console.WriteLine("  users                         список пользователей");
    Console.WriteLine("  stop                          остановить сервер");
}
