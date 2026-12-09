using System.Net;
using System.Net.Sockets;
using System.Text;

using var udp = new UdpClient(7100);

Console.WriteLine("Сервер обнаружения слушает порт 7100");

while (true)
{
    var remote = new IPEndPoint(IPAddress.Any, 0);

    var data = udp.Receive(ref remote);
    var message = Encoding.UTF8.GetString(data);

    Console.WriteLine($"Получен запрос от {remote}.");

    if (message.Trim() == "Где сервер")
    {
        var reply = Encoding.UTF8.GetBytes("Я_СЕРВЕР");

        udp.Send(reply, reply.Length, remote);
        Console.WriteLine($"Ответ отправлен на {remote}.");
    }
}
