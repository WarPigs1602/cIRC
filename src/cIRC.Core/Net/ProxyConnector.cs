using System.Net.Sockets;
using System.Text;

namespace CIrc.Core.Net;

public enum ProxyKind
{
    None,
    Socks4,
    Socks5,
    Http,
}

public sealed class ProxySettings
{
    public ProxyKind Kind { get; set; } = ProxyKind.None;

    public string Host { get; set; } = string.Empty;

    public int Port { get; set; } = 1080;

    public string? Username { get; set; }

    public string? Password { get; set; }

    /// <summary>Resolve the target host name through the proxy instead of locally.</summary>
    public bool ResolveRemotely { get; set; } = true;

    public bool IsEnabled => Kind != ProxyKind.None && !string.IsNullOrWhiteSpace(Host);
}

/// <summary>
/// Establishes tunnels through SOCKS4/SOCKS5/HTTP proxies.
/// </summary>
public static class ProxyConnector
{
    public static async Task NegotiateAsync(
        Stream stream,
        ProxySettings settings,
        string targetHost,
        int targetPort,
        CancellationToken cancellationToken)
    {
        switch (settings.Kind)
        {
            case ProxyKind.Socks5:
                await NegotiateSocks5Async(stream, settings, targetHost, targetPort, cancellationToken).ConfigureAwait(false);
                break;
            case ProxyKind.Socks4:
                await NegotiateSocks4Async(stream, settings, targetHost, targetPort, cancellationToken).ConfigureAwait(false);
                break;
            case ProxyKind.Http:
                await NegotiateHttpAsync(stream, settings, targetHost, targetPort, cancellationToken).ConfigureAwait(false);
                break;
        }
    }

    private static async Task NegotiateSocks5Async(
        Stream stream,
        ProxySettings settings,
        string host,
        int port,
        CancellationToken cancellationToken)
    {
        var hasCredentials = !string.IsNullOrEmpty(settings.Username);
        byte[] greeting = hasCredentials ? [0x05, 0x02, 0x00, 0x02] : [0x05, 0x01, 0x00];
        await stream.WriteAsync(greeting, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);

        var response = new byte[2];
        await ReadExactlyAsync(stream, response, cancellationToken).ConfigureAwait(false);
        if (response[0] != 0x05)
        {
            throw new IOException("SOCKS5 proxy returned an invalid version.");
        }

        switch (response[1])
        {
            case 0x00:
                break;
            case 0x02 when hasCredentials:
            {
                var user = Encoding.UTF8.GetBytes(settings.Username!);
                var password = Encoding.UTF8.GetBytes(settings.Password ?? string.Empty);
                var auth = new byte[3 + user.Length + password.Length];
                auth[0] = 0x01;
                auth[1] = (byte)user.Length;
                user.CopyTo(auth, 2);
                auth[2 + user.Length] = (byte)password.Length;
                password.CopyTo(auth, 3 + user.Length);
                await stream.WriteAsync(auth, cancellationToken).ConfigureAwait(false);
                await stream.FlushAsync(cancellationToken).ConfigureAwait(false);

                var authResponse = new byte[2];
                await ReadExactlyAsync(stream, authResponse, cancellationToken).ConfigureAwait(false);
                if (authResponse[1] != 0x00)
                {
                    throw new IOException("SOCKS5 proxy rejected the credentials.");
                }

                break;
            }

            default:
                throw new IOException("SOCKS5 proxy requires an unsupported authentication method.");
        }

        var hostBytes = Encoding.UTF8.GetBytes(host);
        var request = new byte[7 + hostBytes.Length];
        request[0] = 0x05;
        request[1] = 0x01; // CONNECT
        request[2] = 0x00;
        request[3] = 0x03; // domain name
        request[4] = (byte)hostBytes.Length;
        hostBytes.CopyTo(request, 5);
        request[5 + hostBytes.Length] = (byte)(port >> 8);
        request[6 + hostBytes.Length] = (byte)(port & 0xFF);

        await stream.WriteAsync(request, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);

        var reply = new byte[4];
        await ReadExactlyAsync(stream, reply, cancellationToken).ConfigureAwait(false);
        if (reply[1] != 0x00)
        {
            throw new IOException($"SOCKS5 proxy refused the connection (code {reply[1]}).");
        }

        var skip = reply[3] switch
        {
            0x01 => 4,
            0x04 => 16,
            0x03 => await ReadLengthPrefixAsync(stream, cancellationToken).ConfigureAwait(false),
            _ => throw new IOException("SOCKS5 proxy returned an unknown address type."),
        };

        var discard = new byte[skip + 2];
        await ReadExactlyAsync(stream, discard, cancellationToken).ConfigureAwait(false);
    }

    private static async Task<int> ReadLengthPrefixAsync(Stream stream, CancellationToken cancellationToken)
    {
        var length = new byte[1];
        await ReadExactlyAsync(stream, length, cancellationToken).ConfigureAwait(false);
        return length[0];
    }

    private static async Task NegotiateSocks4Async(
        Stream stream,
        ProxySettings settings,
        string host,
        int port,
        CancellationToken cancellationToken)
    {
        var user = Encoding.UTF8.GetBytes(settings.Username ?? string.Empty);
        var hostBytes = Encoding.UTF8.GetBytes(host);

        // SOCKS4a: invalid IP 0.0.0.x signals that the host name follows.
        var request = new byte[9 + user.Length + hostBytes.Length + 1];
        request[0] = 0x04;
        request[1] = 0x01;
        request[2] = (byte)(port >> 8);
        request[3] = (byte)(port & 0xFF);
        request[4] = 0;
        request[5] = 0;
        request[6] = 0;
        request[7] = 1;
        user.CopyTo(request, 8);
        request[8 + user.Length] = 0;
        hostBytes.CopyTo(request, 9 + user.Length);
        request[^1] = 0;

        await stream.WriteAsync(request, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);

        var reply = new byte[8];
        await ReadExactlyAsync(stream, reply, cancellationToken).ConfigureAwait(false);
        if (reply[1] != 0x5A)
        {
            throw new IOException($"SOCKS4 proxy refused the connection (code {reply[1]}).");
        }
    }

    private static async Task NegotiateHttpAsync(
        Stream stream,
        ProxySettings settings,
        string host,
        int port,
        CancellationToken cancellationToken)
    {
        var builder = new StringBuilder();
        builder.Append($"CONNECT {host}:{port} HTTP/1.1\r\n");
        builder.Append($"Host: {host}:{port}\r\n");
        if (!string.IsNullOrEmpty(settings.Username))
        {
            var token = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{settings.Username}:{settings.Password}"));
            builder.Append($"Proxy-Authorization: Basic {token}\r\n");
        }

        builder.Append("Proxy-Connection: keep-alive\r\n\r\n");
        var payload = Encoding.ASCII.GetBytes(builder.ToString());
        await stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
        await stream.FlushAsync(cancellationToken).ConfigureAwait(false);

        var response = new StringBuilder();
        var buffer = new byte[1];
        while (!response.ToString().EndsWith("\r\n\r\n", StringComparison.Ordinal))
        {
            var read = await stream.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new IOException("HTTP proxy closed the connection during CONNECT.");
            }

            response.Append((char)buffer[0]);
            if (response.Length > 8192)
            {
                throw new IOException("HTTP proxy sent an oversized response.");
            }
        }

        var statusLine = response.ToString().Split("\r\n", 2)[0];
        if (!statusLine.Contains(" 200", StringComparison.Ordinal))
        {
            throw new IOException($"HTTP proxy refused the connection: {statusLine}");
        }
    }

    private static async Task ReadExactlyAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        var offset = 0;
        while (offset < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(offset), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                throw new IOException("Proxy closed the connection unexpectedly.");
            }

            offset += read;
        }
    }

    public static async Task<TcpClient> ConnectAsync(
        ProxySettings? proxy,
        string host,
        int port,
        TimeSpan timeout,
        CancellationToken cancellationToken)
    {
        var client = new TcpClient { NoDelay = true };
        using var timeoutSource = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeoutSource.CancelAfter(timeout);

        var connectHost = proxy?.IsEnabled == true ? proxy.Host : host;
        var connectPort = proxy?.IsEnabled == true ? proxy.Port : port;

        try
        {
            await client.ConnectAsync(connectHost, connectPort, timeoutSource.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            client.Dispose();
            throw new TimeoutException($"Connection to {connectHost}:{connectPort} timed out.");
        }
        catch
        {
            client.Dispose();
            throw;
        }

        return client;
    }
}
