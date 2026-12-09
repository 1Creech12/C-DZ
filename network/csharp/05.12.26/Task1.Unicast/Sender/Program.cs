using System.Net;
using System.Net.Sockets;
using System.Text;

using var udp = new UdpClient();

udp.Client.ReceiveTimeout = 5000;

var server = new IPEndPoint(IPAddress.Parse("127.0.0.1"), 7000);

var data = Encoding.UTF8.GetBytes("Привет!");

udp.Send(data, data.Length, server);
Console.WriteLine($"Отправлено на {server}: Привет!");

var remote = new IPEndPoint(IPAddress.Any, 0);

try
{
    var reply = udp.Receive(ref remote);
    Console.WriteLine($"Ответ сервера: {Encoding.UTF8.GetString(reply)}");
}
catch (SocketException)
{
    Console.WriteLine("Сервер не ответил за 5 секунд.");
}
