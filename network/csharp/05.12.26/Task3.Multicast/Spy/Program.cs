using System.Net;
using System.Net.Sockets;
using System.Text;

using var udp = new UdpClient();

udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);

udp.Client.Bind(new IPEndPoint(IPAddress.Any, 7200));

Console.WriteLine("Посторонний слушает порт 7200, но в группу не вступал. Ожидание...");

var received = 0;

using var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

try
{
    while (true)
    {
        var result = await udp.ReceiveAsync(cts.Token);
        received++;
        Console.WriteLine($"[Spy] Получено: {Encoding.UTF8.GetString(result.Buffer)}");
    }
}
catch (OperationCanceledException)
{

}
finally
{
    Console.WriteLine(received == 0
        ? "Посторонний ничего не получил — multicast доставляется только подписчикам."
        : $"Посторонний получил сообщений: {received}.");
}
