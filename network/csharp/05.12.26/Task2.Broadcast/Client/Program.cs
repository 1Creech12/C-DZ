using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

using var udp = new UdpClient();

udp.EnableBroadcast = true;

udp.Client.ReceiveTimeout = 3000;

var data = Encoding.UTF8.GetBytes("ГДЕ_СЕРВЕР?");
var sent = false;

try
{
    var target = new IPEndPoint(IPAddress.Broadcast, 7100);

    udp.Send(data, data.Length, target);
    sent = true;
    Console.WriteLine("Запрос отправлен на 255.255.255.255:7100. Ждём ответы 3 секунды...");
}
catch (SocketException)
{
    foreach (var address in GetDirectedBroadcasts())
    {
        try
        {
            udp.Send(data, data.Length, new IPEndPoint(address, 7100));
            sent = true;
            Console.WriteLine($"Запрос отправлен на {address}:7100. Ждём ответы 3 секунды...");
        }
        catch (SocketException)
        {
        }
    }
}

if (!sent)
{
    Console.WriteLine("Не удалось отправить broadcast-запрос.");
    return 1;
}

var found = new List<string>();
var remote = new IPEndPoint(IPAddress.Any, 0);

try
{
    while (true)
    { 
        var reply = udp.Receive(ref remote);
        var message = Encoding.UTF8.GetString(reply);

        if (message == "Я_серер")
        {
            found.Add(remote.Address.ToString());
            Console.WriteLine($"Найден сервер по адресу {remote.Address}!");
        }
        else
        {
            Console.WriteLine($"Неизвестный ответ от {remote}: {message}");
        }
    }
}
catch (SocketException)
{
}

if (found.Count == 0)
    Console.WriteLine("Сервер не найден.");
else
    Console.WriteLine($"Всего найдено серверов: {found.Count}.");

return 0;

static IEnumerable<IPAddress> GetDirectedBroadcasts()
{
    foreach (var network in NetworkInterface.GetAllNetworkInterfaces())
    {
        if (network.OperationalStatus != OperationalStatus.Up)
            continue;
        if (network.NetworkInterfaceType == NetworkInterfaceType.Loopback)
            continue;

        foreach (var unicast in network.GetIPProperties().UnicastAddresses)
        {
            if (unicast.Address.AddressFamily != AddressFamily.InterNetwork)
                continue;
            if (unicast.IPv4Mask is null)
                continue;

            var ip = unicast.Address.GetAddressBytes();
            var mask = unicast.IPv4Mask.GetAddressBytes();
            var broadcast = new byte[4];

            for (var i = 0; i < broadcast.Length; i++)
                broadcast[i] = (byte)(ip[i] | (mask[i] ^ 255));

            yield return new IPAddress(broadcast);
        }
    }
}
