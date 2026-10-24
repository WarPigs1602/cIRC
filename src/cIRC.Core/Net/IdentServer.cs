using System.Net;
using System.Net.Sockets;
using System.Text;

namespace CIrc.Core.Net;

public sealed class IdentServer : IAsyncDisposable
{
    private readonly int _port;
    private readonly Func<int, string?> _resolveUsername;
    private Socket? _socket;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoop;

    public IdentServer(int port, Func<int, string?> resolveUsername)
    {
        _port = port;
        _resolveUsername = resolveUsername;
    }

    private readonly object _gate = new();

    public void Start()
    {
        lock (_gate)
        {
            if (_socket is not null)
            {
                return;
            }

            var cts = new CancellationTokenSource();
            Socket socket;
            try
            {
                socket = new Socket(AddressFamily.InterNetworkV6, SocketType.Stream, ProtocolType.Tcp);
                socket.DualMode = true;
                socket.Bind(new IPEndPoint(IPAddress.IPv6Any, _port));
                socket.Listen(10);
            }
            catch
            {
                cts.Dispose();
                throw;
            }

            _cts = cts;
            _socket = socket;
            _acceptLoop = Task.Run(() => AcceptLoopAsync(cts.Token), CancellationToken.None);
        }
    }

    public void Stop()
    {
        Task? loop;
        lock (_gate)
        {
            if (_socket is null && _cts is null)
            {
                return;
            }

            try
            {
                _cts?.Cancel();
            }
            catch (ObjectDisposedException)
            {
            }

            try
            {
                _socket?.Dispose();
            }
            catch (SocketException)
            {
            }

            loop = _acceptLoop;
            _socket = null;
            _cts?.Dispose();
            _cts = null;
            _acceptLoop = null;
        }

        if (loop is not null)
        {
            try
            {
                loop.Wait(TimeSpan.FromSeconds(2));
            }
            catch (AggregateException)
            {
            }
        }
    }

    private async Task AcceptLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            Socket accepted;
            try
            {
                accepted = await _socket!.AcceptAsync(token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (ObjectDisposedException)
            {
                break;
            }
            catch (SocketException)
            {
                break;
            }

            _ = HandleClientAsync(accepted, token);
        }
    }

    private async Task HandleClientAsync(Socket socket, CancellationToken token)
    {
        try
        {
            using var stream = new NetworkStream(socket, ownsSocket: true);
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
            using var linked = CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token);
            var buffer = new byte[128];
            var read = 0;

            while (read < buffer.Length)
            {
                var n = await stream.ReadAsync(buffer.AsMemory(read, buffer.Length - read), linked.Token)
                    .ConfigureAwait(false);
                if (n <= 0)
                {
                    return;
                }

                read += n;
                if (Array.IndexOf(buffer, (byte)'\n', 0, read) >= 0)
                {
                    break;
                }
            }

            var query = Encoding.ASCII.GetString(buffer, 0, read).Trim();
            var response = BuildResponse(query);
            var payload = Encoding.ASCII.GetBytes(response + "\r\n");
            await stream.WriteAsync(payload, linked.Token).ConfigureAwait(false);
            await stream.FlushAsync(linked.Token).ConfigureAwait(false);
        }
        catch
        {
        }
    }

    private string BuildResponse(string query)
    {
        var parts = query.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (parts.Length != 2 ||
            !int.TryParse(parts[0], out var serverPort) ||
            !int.TryParse(parts[1], out var clientPort))
        {
            return "0, 0 : ERROR : INVALID-PORT";
        }

        var username = _resolveUsername(clientPort);
        if (string.IsNullOrEmpty(username))
        {
            return $"{serverPort}, {clientPort} : ERROR : NO-USER";
        }

        var safe = new string(username.Where(static c => c != ' ' && c != '\r' && c != '\n').ToArray());
        if (safe.Length == 0)
        {
            return $"{serverPort}, {clientPort} : ERROR : NO-USER";
        }

        return $"{serverPort}, {clientPort} : USERID : UNIX : {safe}";
    }

    public ValueTask DisposeAsync()
    {
        Stop();
        return ValueTask.CompletedTask;
    }
}
