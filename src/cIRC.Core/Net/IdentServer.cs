using System.Net;
using System.Net.Sockets;
using System.Text;

namespace CIrc.Core.Net;

/// <summary>
/// A minimal RFC 1413 (ident) server. It answers queries for connections owned by this client
/// so IRC servers that require ident accept the connection. Queries that cannot be mapped to a
/// live connection receive an ERROR reply, so no local username information is leaked.
/// </summary>
public sealed class IdentServer : IAsyncDisposable
{
    private readonly int _port;
    private readonly Func<int, string?> _resolveUsername;
    private TcpListener? _listener;
    private CancellationTokenSource? _cts;
    private Task? _acceptLoop;

    /// <summary>
    /// Creates the server. <paramref name="resolveUsername"/> maps the client's local port to the
    /// username that should be reported for that connection, or <c>null</c> when unknown.
    /// </summary>
    public IdentServer(int port, Func<int, string?> resolveUsername)
    {
        _port = port;
        _resolveUsername = resolveUsername;
    }

    /// <summary>Starts listening. Throws if the port cannot be bound (e.g. already in use).</summary>
    public void Start()
    {
        if (_listener is not null)
        {
            return;
        }

        _cts = new CancellationTokenSource();
        _listener = new TcpListener(IPAddress.Any, _port);
        _listener.Start();
        _acceptLoop = Task.Run(() => AcceptLoopAsync(_cts.Token), CancellationToken.None);
    }

    public void Stop()
    {
        _cts?.Cancel();
        try
        {
            _listener?.Stop();
        }
        catch (SocketException)
        {
            // Already stopped.
        }

        _listener = null;
        _cts?.Dispose();
        _cts = null;
        _acceptLoop = null;
    }

    private async Task AcceptLoopAsync(CancellationToken token)
    {
        while (!token.IsCancellationRequested)
        {
            TcpClient client;
            try
            {
                client = await _listener!.AcceptTcpClientAsync(token).ConfigureAwait(false);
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

            _ = HandleClientAsync(client, token);
        }
    }

    private async Task HandleClientAsync(TcpClient client, CancellationToken token)
    {
        try
        {
            using (client)
            using (var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10)))
            using (var linked = CancellationTokenSource.CreateLinkedTokenSource(token, timeout.Token))
            {
                var stream = client.GetStream();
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
        }
        catch
        {
            // Ignore malformed or aborted ident queries.
        }
    }

    private string BuildResponse(string query)
    {
        // Query format: "<server-port>, <client-port>".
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

        // Ident usernames must not contain spaces or control characters.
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
