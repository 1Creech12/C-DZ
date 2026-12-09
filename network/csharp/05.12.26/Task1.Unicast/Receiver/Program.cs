using System.Net;
using System.Net.Sockets;
using System.Text;

using var udp = new UdpClient(7000);

Console.WriteLine("Сервер слушает порт 7000...");

var remote = new IPEndPoint(IPAddress.Any, 0);

var data = udp.Receive(ref remote);

var message = Encoding.UTF8.GetString(data);
Console.WriteLine($"Получено от {remote} → {message}");

var reply = Encoding.UTF8.GetBytes("Сообщение получено.");
udp.Send(reply, reply.Length, remote);

Console.WriteLine("Ответ отправлен.");
