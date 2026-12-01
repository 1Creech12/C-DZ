using System.Net;
using System.Net.Sockets;

namespace Network.Core;

public sealed class ChatServer : IAsyncDisposable
{
    private readonly object _sync = new();
    private readonly List<TcpClient> _clients = new();

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptTask;
    private LineChannel? _channel;
    private int _busy;

    public event Action<string>? Log;

    public event Action<string>? MessageReceived;

    public event Action<string>? MessageSent;

    public event Action<bool>? ConnectionChanged;

    public bool ComputerMode { get; set; }

    public bool IsRunning
    {
        get { lock (_sync) return _listener is not null; }
    }

    public bool HasClient => Volatile.Read(ref _busy) == 1;

    public void Start(int port)
    {
        lock (_sync)
        {
            if (_listener is not null)
                throw new InvalidOperationException("Сервер уже запущен.");

            var listener = new TcpListener(IPAddress.Any, port);
            listener.Start();

            _listener = listener;
            _cts = new CancellationTokenSource();
            _acceptTask = Task.Run(() => AcceptLoopAsync(listener, _cts.Token));
        }

        Log?.Invoke("Сервер запущен. Ожидание подключения клиента...");
    }

    public async Task StopAsync()
    {
        TcpListener? listener;
        CancellationTokenSource? cts;
        Task? acceptTask;
        List<TcpClient> clients;

        lock (_sync)
        {
            listener = _listener;
            cts = _cts;
            acceptTask = _acceptTask;
            clients = _clients.ToList();

            _listener = null;
            _cts = null;
            _acceptTask = null;
            _clients.Clear();
        }

        if (listener is null)
            return;

        CloseCurrent();
        cts!.Cancel();
        listener.Stop();

        foreach (var client in clients)
            EchoServer.CloseQuietly(client);

        await EchoServer.IgnoreErrorsAsync(acceptTask);
        cts.Dispose();
        Log?.Invoke("Сервер остановлен.");
    }

    private async Task AcceptLoopAsync(TcpListener listener, CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await listener.AcceptTcpClientAsync(ct);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException) when (ct.IsCancellationRequested)
            {
                break;
            }

            if (Interlocked.CompareExchange(ref _busy, 1, 0) == 1)
            {
                Log?.Invoke("Подключение отклонено: сервер уже занят другим клиентом.");
                EchoServer.CloseQuietly(client);
                continue;
            }

            lock (_sync)
                _clients.Add(client);

            _ = HandleSessionAsync(client, ct);
        }
    }

    private async Task HandleSessionAsync(TcpClient tcp, CancellationToken ct)
    {
        await using var channel = LineChannel.FromAccepted(tcp);
        var ip = channel.RemoteAddress;

        lock (_sync)
            _channel = channel;

        ConnectionChanged?.Invoke(true);
        Log?.Invoke($"Клиент {ip} подключился.");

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
                    Log?.Invoke("Клиент попрощался: Bye.");
                    await TryWriteAsync(channel, "Bye", ct);
                    break;
                }

                MessageReceived?.Invoke(line);

                if (ComputerMode)
                {
                    await Task.Delay(500, ct);
                    var phrase = PhraseBank.Next();
                    await channel.WriteLineAsync(phrase, ct);
                    MessageSent?.Invoke(phrase);
                }
            }
        }
        catch (OperationCanceledException)
        {
            
        }
        catch (IOException)
        {
            
        }
        catch (SocketException)
        {
            
        }
        catch (ObjectDisposedException)
        {
            
        }
        finally
        {
            lock (_sync)
            {
                if (ReferenceEquals(_channel, channel))
                    _channel = null;
                _clients.Remove(tcp);
            }

            Interlocked.Exchange(ref _busy, 0);
            ConnectionChanged?.Invoke(false);
            Log?.Invoke($"Соединение с {ip} закрыто.");
        }
    }

    public async Task<bool> SendAsync(string text, CancellationToken ct = default)
    {
        LineChannel? channel;
        lock (_sync)
            channel = _channel;

        if (channel is null)
            return false;

        await channel.WriteLineAsync(text, ct);
        MessageSent?.Invoke(text);

        if (IsBye(text))
        {
            Log?.Invoke("Вы попрощались: Bye.");
            _ = CloseAfterFlushAsync();
        }

        return true;
    }

    public async Task DisconnectAsync()
    {
        LineChannel? channel;
        lock (_sync)
            channel = _channel;

        if (channel is null)
            return;

        try
        {
            await channel.WriteLineAsync("Bye");
            MessageSent?.Invoke("Bye");
            Log?.Invoke("Вы попрощались: Bye.");
        }
        catch
        {

        }

        await Task.Delay(150);
        CloseCurrent();
    }

    private async Task CloseAfterFlushAsync()
    {
        await Task.Delay(150);
        CloseCurrent();
    }

    private void CloseCurrent()
    {
        LineChannel? channel;
        lock (_sync)
        {
            channel = _channel;
            _channel = null;
        }

        channel?.Close();
    }

    private static bool IsBye(string text)
        => string.Equals(text.Trim(), "Bye", StringComparison.OrdinalIgnoreCase);

    private static async Task TryWriteAsync(LineChannel channel, string text, CancellationToken ct)
    {
        try
        {
            await channel.WriteLineAsync(text, ct);
        }
        catch
        {

        }
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
