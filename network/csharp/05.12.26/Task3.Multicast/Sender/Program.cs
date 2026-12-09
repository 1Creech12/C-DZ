using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

using var udp = new UdpClient();

var group = new IPEndPoint(IPAddress.Parse("239.1.1.1"), 7200);

var number = 1;

while (true)
{
    var message = $"Привет группе! Сообщение №{number}";
    var data = Encoding.UTF8.GetBytes(message);

    if (TrySend(udp, data, group))
        Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] Отправлено: {message}");
    else
        Console.WriteLine("Не удалось отправить multicast-сообщение.");

    number++;

    await Task.Delay(2000);
}

static bool TrySend(UdpClient udp, byte[] data, IPEndPoint group)
{
    foreach (var address in GetLocalAddresses())
    {
        try
        {
            udp.Client.SetSocketOption(
                SocketOptionLevel.IP,
                SocketOptionName.MulticastInterface,
                address.GetAddressBytes());

            udp.Send(data, data.Length, group);
            return true;
        }
        catch (SocketException)
        {
        }
    }

    return false;
}

static IEnumerable<IPAddress> GetLocalAddresses()
{
    foreach (var network in NetworkInterface.GetAllNetworkInterfaces())
    {
        if (network.OperationalStatus != OperationalStatus.Up)
            continue;
        if (network.NetworkInterfaceType == NetworkInterfaceType.Loopback)
            continue;

        foreach (var unicast in network.GetIPProperties().UnicastAddresses)
        {
            if (unicast.Address.AddressFamily == AddressFamily.InterNetwork)
                yield return unicast.Address;
        }
    }

    yield return IPAddress.Loopback;
}
