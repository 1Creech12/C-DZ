namespace Network.Core;

public sealed class ChatClient : IAsyncDisposable
{
    private const int AutoMessageLimit = 8;

    private readonly object _sync = new();

    private LineChannel? _channel;
    private CancellationTokenSource? _cts;
    private Task? _receiveTask;
    private bool _computerMode;
    private int _autoSent;
    private int _closed;

    public event Action<string>? Log;
    public event Action<string>? MessageReceived;
    public event Action<string>? MessageSent;
    public event Action<bool>? ConnectionChanged;

    public bool IsConnected
    {
        get { lock (_sync) return _channel is not null; }
    }

    public async Task ConnectAsync(string host, int port, bool computerMode, CancellationToken ct = default)
    {
        lock (_sync)
        {
            if (_channel is not null)
                throw new InvalidOperationException("Соединение уже установлено.");
        }

        var channel = await LineChannel.ConnectAsync(host, port, ct);
        var cts = new CancellationTokenSource();

        lock (_sync)
        {
            if (_channel is not null)
            {
                channel.Close();
                cts.Dispose();
                throw new InvalidOperationException("Соединение уже установлено.");
            }

            _channel = channel;
            _cts = cts;
            _computerMode = computerMode;
            _autoSent = 0;
            _closed = 0;
            _receiveTask = Task.Run(() => ReceiveLoopAsync(channel, cts.Token));
        }

        Log?.Invoke($"Соединение с {host}:{port} установлено.");
        ConnectionChanged?.Invoke(true);

        if (computerMode)
            _ = StartComputerConversationAsync(channel, cts.Token);
    }

    public async Task SendAsync(string text, CancellationToken ct = default)
    {
        LineChannel? channel;
        lock (_sync)
            channel = _channel;

        if (channel is null)
            throw new InvalidOperationException("Нет соединения с сервером.");

        await channel.WriteLineAsync(text, ct);
        MessageSent?.Invoke(text);

        if (IsBye(text))
        {
            Log?.Invoke("Вы попрощались: Bye.");
            _ = CloseAfterFlushAsync();
        }
    }

    public async Task DisconnectAsync()
    {
        LineChannel? channel;
        lock (_sync)
            channel = _channel;

        if (channel is null)
        {
            CloseInternal();
            return;
        }

        try
        {
            await channel.WriteLineAsync("Bye");
            MessageSent?.Invoke("Bye");
            Log?.Invoke("Вы попрощались: Bye.");
        }
        catch
        {
        }

        await Task.Delay(200);
        CloseInternal();
    }

    private async Task ReceiveLoopAsync(LineChannel channel, CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested)
            {
                var line = await channel.ReadLineAsync(ct);
                if (line is null)
                    break;

                line = line.Trim();
                if (line.Length == 0)
                    continue;

                if (IsBye(line))
                {
                    Log?.Invoke("Сервер попрощался: Bye.");
                    break;
                }

                MessageReceived?.Invoke(line);

                if (_computerMode)
                    await AutoReplyAsync(channel, ct);
            }
        }
        catch (OperationCanceledException)
        {}
        catch (IOException)
        {}
        catch (System.Net.Sockets.SocketException)
        {}
        catch (ObjectDisposedException)
        {}
        finally
        {
            CloseInternal();
        }
    }

    private async Task StartComputerConversationAsync(LineChannel channel, CancellationToken ct)
    {
        try
        {
            await Task.Delay(400, ct);
            var phrase = PhraseBank.Next();
            await channel.WriteLineAsync(phrase, ct);
            MessageSent?.Invoke(phrase);
        }
        catch (OperationCanceledException)
        {}
        catch
        {}
    }

    private async Task AutoReplyAsync(LineChannel channel, CancellationToken ct)
    {
        await Task.Delay(600, ct);

        var sent = Interlocked.Increment(ref _autoSent);
        if (sent >= AutoMessageLimit)
        {
            await channel.WriteLineAsync("Bye", ct);
            MessageSent?.Invoke("Bye");
            Log?.Invoke("Компьютер (клиент) завершил беседу: Bye.");
            await Task.Delay(150);
            CloseInternal();
            return;
        }

        var phrase = PhraseBank.Next();
        await channel.WriteLineAsync(phrase, ct);
        MessageSent?.Invoke(phrase);
    }

    private async Task CloseAfterFlushAsync()
    {
        await Task.Delay(150);
        CloseInternal();
    }

    private void CloseInternal()
    {
        if (Interlocked.Exchange(ref _closed, 1) == 1)
            return;

        LineChannel? channel;
        CancellationTokenSource? cts;
        lock (_sync)
        {
            channel = _channel;
            cts = _cts;
            _channel = null;
            _cts = null;
        }

        try
        {
            cts?.Cancel();
        }
        catch
        {}

        channel?.Close();
        cts?.Dispose();

        ConnectionChanged?.Invoke(false);
        Log?.Invoke("Соединение закрыто.");
    }

    private static bool IsBye(string text)
        => string.Equals(text.Trim(), "Bye", StringComparison.OrdinalIgnoreCase);

    public async ValueTask DisposeAsync()
    {
        CloseInternal();

        Task? receiveTask;
        lock (_sync)
            receiveTask = _receiveTask;

        await EchoServer.IgnoreErrorsAsync(receiveTask);
    }
}
