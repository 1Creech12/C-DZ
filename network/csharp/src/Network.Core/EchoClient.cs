namespace Network.Core;

public sealed class EchoClient : IAsyncDisposable
{
    private readonly object _sync = new();
    private LineChannel? _channel;

    public event Action<string>? Log;

    public bool IsConnected
    {
        get { lock (_sync) return _channel is not null; }
    }

    public async Task ConnectAsync(string host, int port, CancellationToken ct = default)
    {
        lock (_sync)
        {
            if (_channel is not null)
                throw new InvalidOperationException("Соединение уже установлено.");
        }

        var channel = await LineChannel.ConnectAsync(host, port, ct);

        lock (_sync)
        {
            if (_channel is not null)
            {
                channel.Close();
                throw new InvalidOperationException("Соединение уже установлено.");
            }

            _channel = channel;
        }

        Log?.Invoke($"Соединение с {host}:{port} установлено.");
    }

    public async Task<string> SendAsync(string message, CancellationToken ct = default)
    {
        LineChannel channel;
        lock (_sync)
            channel = _channel ?? throw new InvalidOperationException("Нет соединения с сервером.");

        await channel.WriteLineAsync(message, ct);

        var reply = await channel.ReadLineAsync(ct);
        if (reply is null)
        {
            await DisconnectAsync();
            throw new IOException("Сервер закрыл соединение.");
        }

        return reply;
    }

    public async Task DisconnectAsync()
    {
        LineChannel? channel;
        lock (_sync)
        {
            channel = _channel;
            _channel = null;
        }

        if (channel is null)
            return;

        await channel.DisposeAsync();
        Log?.Invoke("Соединение закрыто.");
    }

    public async ValueTask DisposeAsync() => await DisconnectAsync();
}
