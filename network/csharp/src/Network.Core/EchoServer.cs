using System.Net;
using System.Net.Sockets;

namespace Network.Core;

public sealed class EchoServer : IAsyncDisposable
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

    public int ClientCount
    {
        get { lock (_sync) return _clients.Count; }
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

        Log?.Invoke("Сервер запущен. Ожидание подключений...");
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
                CloseQuietly(client);
            _clients.Clear();
        }

        if (listener is null)
            return;

        cts!.Cancel();
        listener.Stop();

        await IgnoreErrorsAsync(acceptTask);
        await IgnoreErrorsAsync(Task.WhenAll(clientTasks));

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
        Log?.Invoke($"Подключился клиент: {channel.RemoteAddress}");

        try
        {
            while (!ct.IsCancellationRequested)
            {
                var request = await channel.ReadLineAsync(ct);
                if (request is null)
                    break;

                Log?.Invoke($"Получено сообщение: {request}");

                const string reply = "Hello from server!";
                await channel.WriteLineAsync(reply, ct);
                Log?.Invoke($"Отправлено: {reply}");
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
                _clients.Remove(tcp);

            Log?.Invoke($"Клиент {channel.RemoteAddress} отключился.");
        }
    }

    internal static void CloseQuietly(TcpClient client)
    {
        try
        {
            client.Close();
        }
        catch
        {
            
        }
    }

    internal static async Task IgnoreErrorsAsync(Task? task)
    {
        if (task is null)
            return;

        try
        {
            await task;
        }
        catch
        {
            
        }
    }

    public async ValueTask DisposeAsync() => await StopAsync();
}
