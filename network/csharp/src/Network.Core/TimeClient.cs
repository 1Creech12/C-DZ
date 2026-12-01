namespace Network.Core;

public sealed class TimeClient
{
    public event Action<string>? Log;

    public async Task<string> RequestAsync(string host, int port, string request, CancellationToken ct = default)
    {
        await using var channel = await LineChannel.ConnectAsync(host, port, ct);
        var ip = channel.RemoteAddress;

        await channel.WriteLineAsync(request, ct);
        Log?.Invoke($"В {DateTime.Now:HH:mm} отправлен запрос: {request}");

        var reply = await channel.ReadLineAsync(ct)
                    ?? throw new IOException("Сервер закрыл соединение, не отправив ответ.");

        Log?.Invoke($"В {DateTime.Now:HH:mm} от {ip} получена строка: {reply}");

        return reply;
    }
}
