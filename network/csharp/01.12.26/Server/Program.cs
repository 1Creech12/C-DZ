using System.Text;

Console.OutputEncoding = Encoding.UTF8;

const int port = 21000;
const int maxClients = 3;
const int maxQuotes = 5;

await using var server = new QuoteServer(maxClients, maxQuotes);

Console.WriteLine("Генератор цитат — сервер");
Console.WriteLine($"Порт: {port}");
Console.WriteLine($"Максимум клиентов: {maxClients}");
Console.WriteLine($"Цитат на клиента: {maxQuotes}");
Console.WriteLine("Демо-доступ:");
foreach (var user in server.Users)
    Console.WriteLine($"  {user.Key} / {user.Value}");

Console.WriteLine();
Console.WriteLine($"Каталог цитат ({server.Quotes.Count}):");
for (var i = 0; i < server.Quotes.Count; i++)
    Console.WriteLine($"  {i + 1}. {server.Quotes[i]}");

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


var stopRequested = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    stopRequested.TrySetResult();
};

await stopRequested.Task;
await server.StopAsync();
Console.WriteLine("Сервер завершил работу.");
return 0;
