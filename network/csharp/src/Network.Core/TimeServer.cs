using System.Net;
using System.Net.Sockets;

namespace Network.Core;

public sealed class TimeServer : IAsyncDisposable
{
    private readonly object _sync = new();
    private readonly List<TcpClient> _clients = new();
    private readonly List<Task> _clientTasks = new();

    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptTask;

    public event Action<string>? Log;

    public bool IsRunning
    {
        get { lock (_sync) return _listener is not null; }
    }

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

        Log?.Invoke("Сервер времени и даты запущен. Ожидание подключений...");
    }

    public async Task StopAsync()
    {
        TcpListener? listener;
        CancellationTokenSource? cts;
        Task? acceptTask;
        List<Task> clientTasks;

        lock (_sync)
        {
            listener = _listener;
            cts = _cts;
            acceptTask = _acceptTask;
            clientTasks = _clientTasks.ToList();
            _listener = null;
            _cts = null;
            _acceptTask = null;

            foreach (var client in _clients)
                EchoServer.CloseQuietly(client);
            _clients.Clear();
        }

        if (listener is null)
            return;

        cts!.Cancel();
        listener.Stop();

        await EchoServer.IgnoreErrorsAsync(acceptTask);
        await EchoServer.IgnoreErrorsAsync(Task.WhenAll(clientTasks));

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

            lock (_sync)
                _clients.Add(client);

            var task = HandleClientAsync(client, ct);
            lock (_sync)
                _clientTasks.Add(task);
        }
    }

    private async Task HandleClientAsync(TcpClient tcp, CancellationToken ct)
    {
        await using var channel = LineChannel.FromAccepted(tcp);
        var ip = channel.RemoteAddress;
        Log?.Invoke($"Подключился клиент: {ip}");

        try
        {
            var request = (await channel.ReadLineAsync(ct))?.Trim();
            if (request is null)
                return;

            Log?.Invoke($"В {DateTime.Now:HH:mm} от {ip} получена строка: {request}");

            var reply = request.ToLowerInvariant() switch
            {
                "time" or "1" => DateTime.Now.ToString("HH:mm:ss"),
                "date" or "2" => DateTime.Now.ToString("dd.MM.yyyy"),
                _ => "Ошибка: неизвестный запрос, ожидается time или date"
            };

            await channel.WriteLineAsync(reply, ct);
            Log?.Invoke($"В {DateTime.Now:HH:mm} клиенту {ip} отправлена строка: {reply}");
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
                _clients.Remove(tcp);

            Log?.Invoke($"Клиент {ip} отключился.");
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
