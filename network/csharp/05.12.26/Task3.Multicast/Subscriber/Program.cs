using System.Net;
using System.Net.Sockets;
using System.Text;

var group = IPAddress.Parse("239.1.1.1");

using var udp = new UdpClient();

udp.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);

udp.Client.Bind(new IPEndPoint(IPAddress.Any, 7200));

try
{
    udp.JoinMulticastGroup(group);
}
catch (SocketException)
{
}

try
{
    udp.JoinMulticastGroup(group, IPAddress.Loopback);
}
catch (SocketException)
{
}

Console.WriteLine("Подписчик вступил в группу 239.1.1.1:7200. Ожидание сообщений...");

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
        var message = Encoding.UTF8.GetString(result.Buffer);
        Console.WriteLine($"[Multicast] {message}");
    }
}
catch (OperationCanceledException)
{
    
}
finally
{
    try
    {
        udp.DropMulticastGroup(group);
    }
    catch (SocketException)
    {
    }

    Console.WriteLine("Подписчик вышел из группы.");
}
