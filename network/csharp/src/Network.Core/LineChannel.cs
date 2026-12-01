using System.Net;
using System.Net.Sockets;
using System.Text;

namespace Network.Core;

public sealed class LineChannel : IAsyncDisposable
{
    private readonly TcpClient _client;
    private readonly StreamReader _reader;
    private readonly StreamWriter _writer;
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    private LineChannel(TcpClient client)
    {
        _client = client;
        _client.NoDelay = true;

        var stream = client.GetStream();
        _reader = new StreamReader(stream, new UTF8Encoding(false), detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
        _writer = new StreamWriter(stream, new UTF8Encoding(false), bufferSize: 4096, leaveOpen: true)
        {
            AutoFlush = true,
            NewLine = "\n"
        };
    }

    public string RemoteAddress =>
        (_client.Client.RemoteEndPoint as IPEndPoint)?.Address.ToString() ?? "?";

    public bool Connected => _client.Connected;

    public static async Task<LineChannel> ConnectAsync(string host, int port, CancellationToken ct = default)
    {
        var client = new TcpClient();
        try
        {
            await client.ConnectAsync(host, port, ct);
            return new LineChannel(client);
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    internal static LineChannel FromAccepted(TcpClient client) => new(client);

    public async Task<string?> ReadLineAsync(CancellationToken ct = default)
        => await _reader.ReadLineAsync(ct);

    public async Task WriteLineAsync(string line, CancellationToken ct = default)
    {
        await _writeLock.WaitAsync(ct);
        try
        {
            await _writer.WriteLineAsync(line.AsMemory(), ct);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    public void Close()
    {
        try
        {
            _client.Close();
        }
        catch
        {

        }
    }

    public async ValueTask DisposeAsync()
    {
        Close();
        _reader.Dispose();
        _writer.Dispose();
        _writeLock.Dispose();
        await Task.CompletedTask;
    }
}
