using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography.X509Certificates;
using System.Threading.Channels;
using CIrc.Core.Irc;

namespace CIrc.Core.Net;

public enum IrcConnectionState
{
    Disconnected,
    Connecting,
    Connected,
    Disconnecting,
}

public enum SendPriority
{
    /// <summary>Queued and rate limited.</summary>
    Normal = 0,

    /// <summary>Sent before normal traffic but still rate limited.</summary>
    High = 1,

    /// <summary>Bypasses the flood queue entirely (PONG, CAP, AUTHENTICATE).</summary>
    Immediate = 2,
}

/// <summary>
/// Token bucket configuration for outgoing traffic.
/// </summary>
public sealed class FloodSettings
{
    public bool Enabled { get; set; } = true;

    /// <summary>Number of messages that may be sent back to back.</summary>
    public int BurstSize { get; set; } = 5;

    /// <summary>Sustained send rate in messages per second.</summary>
    public double MessagesPerSecond { get; set; } = 1.0;

    /// <summary>Additional delay in milliseconds applied per 100 bytes of payload.</summary>
    public int BytePenaltyMilliseconds { get; set; } = 0;

    public static FloodSettings Unlimited => new() { Enabled = false };
}

public sealed class IrcConnectionOptions
{
    public string Host { get; set; } = "localhost";

    public int Port { get; set; } = 6697;

    public bool UseTls { get; set; } = true;

    /// <summary>Negotiate TLS after connecting in plain text using the STARTTLS extension.</summary>
    public bool UseStartTls { get; set; }

    public bool AcceptInvalidCertificates { get; set; }

    /// <summary>Pinned SHA-256 (or SHA-512) certificate fingerprint, hex encoded.</summary>
    public string? PinnedFingerprint { get; set; }

    public string? ClientCertificatePath { get; set; }

    public string? ClientCertificateKeyPath { get; set; }

    public string? ClientCertificatePassword { get; set; }

    public string? SniHost { get; set; }

    public bool CheckCertificateRevocation { get; set; }

    /// <summary>Prefer IPv6 when resolving the server hostname.</summary>
    public bool UseIpv6 { get; set; }

    public SslProtocols TlsProtocols { get; set; } = SslProtocols.Tls12 | SslProtocols.Tls13;

    public IrcTextEncoding Encoding { get; set; } = IrcTextEncoding.Default;

    public ProxySettings? Proxy { get; set; }

    public TimeSpan ConnectTimeout { get; set; } = TimeSpan.FromSeconds(30);

    /// <summary>Interval of client initiated PINGs when the connection is idle.</summary>
    public TimeSpan PingInterval { get; set; } = TimeSpan.FromSeconds(120);

    /// <summary>Maximum silence before the connection is considered dead.</summary>
    public TimeSpan PingTimeout { get; set; } = TimeSpan.FromSeconds(300);

    public FloodSettings Flood { get; set; } = new();

    /// <summary>Maximum size of the message part in bytes, excluding tags.</summary>
    public int MaxLineBytes { get; set; } = 512;

    /// <summary>Maximum size of the tag part in bytes as defined by IRCv3 message-tags.</summary>
    public int MaxTagBytes { get; set; } = 8191;

    /// <summary>Bind the outgoing socket to a specific local address.</summary>
    public string? BindAddress { get; set; }
}

public sealed class IrcMessageEventArgs(IrcMessage message) : EventArgs
{
    public IrcMessage Message { get; } = message;
}

public sealed class RawLineEventArgs(string line, bool outgoing) : EventArgs
{
    public string Line { get; } = line;

    public bool Outgoing { get; } = outgoing;
}

public sealed class ConnectionClosedEventArgs(string? reason, Exception? error, bool expected) : EventArgs
{
    public string? Reason { get; } = reason;

    public Exception? Error { get; } = error;

    public bool Expected { get; } = expected;
}

public sealed class ConnectionStateEventArgs(IrcConnectionState state) : EventArgs
{
    public IrcConnectionState State { get; } = state;
}

/// <summary>
/// A single IRC server connection: TCP/TLS transport, line framing, flood protection and
/// keep-alive handling. Protocol semantics live in <see cref="Client.IrcClient"/>.
/// </summary>
public sealed class IrcConnection : IAsyncDisposable
{
    private readonly IrcConnectionOptions _options;
    private readonly Channel<OutgoingLine> _normalQueue = Channel.CreateUnbounded<OutgoingLine>(new UnboundedChannelOptions
    {
        SingleReader = true,
    });

    private readonly Channel<OutgoingLine> _priorityQueue = Channel.CreateUnbounded<OutgoingLine>(new UnboundedChannelOptions
    {
        SingleReader = true,
    });

    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private TcpClient? _tcpClient;
    private Stream? _stream;
    private SslStream? _sslStream;
    private CancellationTokenSource? _lifetime;
    private Task? _readLoop;
    private Task? _writeLoop;
    private Task? _keepAliveLoop;
    private X509Certificate2? _clientCertificate;
    private TaskCompletionSource<bool>? _tlsUpgradeRequest;
    private double _tokens;
    private DateTime _lastRefill = DateTime.UtcNow;
    private DateTime _lastActivity = DateTime.UtcNow;
    private int _disposed;

    public IrcConnection(IrcConnectionOptions options)
    {
        _options = options;
        var burstSize = Math.Clamp(options.Flood.BurstSize, 1, 100);
        var messagesPerSecond = Math.Clamp(options.Flood.MessagesPerSecond, 0.01, 100);
        options.Flood.BurstSize = burstSize;
        options.Flood.MessagesPerSecond = messagesPerSecond;
        _tokens = burstSize;
    }

    private readonly record struct OutgoingLine(string Line, bool CountsAgainstFloodLimit);

    public IrcConnectionOptions Options => _options;

    public IrcConnectionState State { get; private set; } = IrcConnectionState.Disconnected;

    public bool IsConnected => State == IrcConnectionState.Connected;

    /// <summary>Local TCP port this connection originates from, used to answer ident queries.</summary>
    public int? LocalPort { get; private set; }

    public bool IsTlsActive => _sslStream is not null;

    public string? TlsProtocol { get; private set; }

    public string? TlsCipherSuite { get; private set; }

    public string? RemoteCertificateFingerprint { get; private set; }

    public string? RemoteCertificateSubject { get; private set; }

    public bool HasClientCertificate => _clientCertificate is not null;

    public DateTime LastActivityUtc => _lastActivity;

    public event EventHandler<IrcMessageEventArgs>? MessageReceived;

    public event EventHandler<RawLineEventArgs>? RawLine;

    public event EventHandler<ConnectionStateEventArgs>? StateChanged;

    public event EventHandler<ConnectionClosedEventArgs>? Closed;

    public event EventHandler<string>? Diagnostic;

    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (State is not IrcConnectionState.Disconnected)
        {
            throw new InvalidOperationException("The connection is already in use.");
        }

        SetState(IrcConnectionState.Connecting);
        _lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

        try
        {
            _tcpClient = await ProxyConnector.ConnectAsync(
                _options.Proxy,
                _options.Host,
                _options.Port,
                _options.ConnectTimeout,
                _lifetime.Token).ConfigureAwait(false);

            if (_tcpClient.Client.LocalEndPoint is IPEndPoint local)
            {
                LocalPort = local.Port;
            }

            _stream = _tcpClient.GetStream();

            if (_options.Proxy?.IsEnabled == true)
            {
                await ProxyConnector.NegotiateAsync(_stream, _options.Proxy, _options.Host, _options.Port, _lifetime.Token)
                    .ConfigureAwait(false);
                Diagnostic?.Invoke(this, $"Proxy tunnel established via {_options.Proxy.Kind} {_options.Proxy.Host}:{_options.Proxy.Port}");
            }

            if (_options.UseTls && !_options.UseStartTls)
            {
                await StartTlsAsync(_lifetime.Token).ConfigureAwait(false);
            }

            _lastActivity = DateTime.UtcNow;
            SetState(IrcConnectionState.Connected);

            _readLoop = Task.Run(() => ReadLoopAsync(_lifetime.Token), CancellationToken.None);
            _writeLoop = Task.Run(() => WriteLoopAsync(_lifetime.Token), CancellationToken.None);
            _keepAliveLoop = Task.Run(() => KeepAliveLoopAsync(_lifetime.Token), CancellationToken.None);
        }
        catch
        {
            await CleanupAsync().ConfigureAwait(false);
            SetState(IrcConnectionState.Disconnected);
            throw;
        }
    }

    /// <summary>
    /// Requests a TLS upgrade (STARTTLS). The upgrade is performed by the read loop once the
    /// current line has been dispatched, so callers must invoke this after RPL_STARTTLS.
    /// </summary>
    public Task UpgradeToTlsAsync()
    {
        var request = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        _tlsUpgradeRequest = request;
        return request.Task;
    }

    private async Task StartTlsAsync(CancellationToken cancellationToken)
    {
        _clientCertificate ??= CertificateTools.LoadClientCertificate(
            _options.ClientCertificatePath,
            _options.ClientCertificatePassword,
            _options.ClientCertificateKeyPath);

        var validation = CertificateTools.CreateValidationCallback(
            _options.PinnedFingerprint,
            _options.AcceptInvalidCertificates,
            message => Diagnostic?.Invoke(this, message),
            fingerprint => RemoteCertificateFingerprint = fingerprint);

        var sslStream = new SslStream(_stream!, leaveInnerStreamOpen: false, validation);
        var authOptions = new SslClientAuthenticationOptions
        {
            TargetHost = string.IsNullOrWhiteSpace(_options.SniHost) ? _options.Host : _options.SniHost,
            EnabledSslProtocols = _options.TlsProtocols,
            CertificateRevocationCheckMode = _options.CheckCertificateRevocation
                ? X509RevocationMode.Online
                : X509RevocationMode.NoCheck,
        };

        if (_clientCertificate is not null)
        {
            authOptions.ClientCertificates = new X509CertificateCollection { _clientCertificate };
        }

        await sslStream.AuthenticateAsClientAsync(authOptions, cancellationToken).ConfigureAwait(false);

        _sslStream = sslStream;
        _stream = sslStream;
        TlsProtocol = sslStream.SslProtocol.ToString();
        TlsCipherSuite = sslStream.NegotiatedCipherSuite.ToString();
        RemoteCertificateSubject = sslStream.RemoteCertificate?.Subject;
        if (sslStream.RemoteCertificate is not null)
        {
            RemoteCertificateFingerprint = CertificateTools.GetSha256Fingerprint(sslStream.RemoteCertificate);
        }

        Diagnostic?.Invoke(this, $"TLS established: {TlsProtocol} / {TlsCipherSuite}");
    }

    private async Task ReadLoopAsync(CancellationToken cancellationToken)
    {
        var buffer = new byte[16 * 1024];
        var pending = new List<byte>(1024);
        Exception? failure = null;

        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                var read = await _stream!.ReadAsync(buffer, cancellationToken).ConfigureAwait(false);
                if (read <= 0)
                {
                    break;
                }

                _lastActivity = DateTime.UtcNow;

                for (var i = 0; i < read; i++)
                {
                    var b = buffer[i];
                    if (b == (byte)'\n')
                    {
                        DispatchLine(pending);
                        pending.Clear();

                        var upgrade = _tlsUpgradeRequest;
                        if (upgrade is not null)
                        {
                            _tlsUpgradeRequest = null;
                            try
                            {
                                await StartTlsAsync(cancellationToken).ConfigureAwait(false);
                                upgrade.TrySetResult(true);
                            }
                            catch (Exception ex)
                            {
                                upgrade.TrySetException(ex);
                                throw;
                            }
                        }
                    }
                    else if (b != (byte)'\r')
                    {
                        pending.Add(b);
                        if (pending.Count > 16384)
                        {
                            pending.Clear();
                            Diagnostic?.Invoke(this, "Discarded an oversized protocol line.");
                        }
                    }
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on disconnect.
        }
        catch (Exception ex)
        {
            failure = ex;
        }

        var expected = State == IrcConnectionState.Disconnecting || cancellationToken.IsCancellationRequested;
        await CleanupAsync().ConfigureAwait(false);
        SetState(IrcConnectionState.Disconnected);
        Closed?.Invoke(this, new ConnectionClosedEventArgs(failure?.Message ?? "Connection closed", failure, expected));
    }

    private void DispatchLine(List<byte> bytes)
    {
        if (bytes.Count == 0)
        {
            return;
        }

        var line = _options.Encoding.Decode(System.Runtime.InteropServices.CollectionsMarshal.AsSpan(bytes));
        if (line.Length == 0)
        {
            return;
        }

        RawLine?.Invoke(this, new RawLineEventArgs(line, false));

        if (IrcMessage.TryParse(line, out var message))
        {
            MessageReceived?.Invoke(this, new IrcMessageEventArgs(message));
        }
        else
        {
            Diagnostic?.Invoke(this, $"Ignored malformed line: {line}");
        }
    }

    private async Task WriteLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                OutgoingLine item;
                if (_priorityQueue.Reader.TryRead(out item) || _normalQueue.Reader.TryRead(out item))
                {
                    if (item.CountsAgainstFloodLimit)
                    {
                        await WaitForTokenAsync(item.Line.Length, cancellationToken).ConfigureAwait(false);
                    }

                    await WriteLineAsync(item.Line, cancellationToken).ConfigureAwait(false);
                    continue;
                }

                var priorityWait = _priorityQueue.Reader.WaitToReadAsync(cancellationToken).AsTask();
                var normalWait = _normalQueue.Reader.WaitToReadAsync(cancellationToken).AsTask();
                await Task.WhenAny(priorityWait, normalWait).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on disconnect.
        }
        catch (Exception ex)
        {
            Diagnostic?.Invoke(this, $"Write loop failed: {ex.Message}");
        }
    }

    private async Task WaitForTokenAsync(int payloadLength, CancellationToken cancellationToken)
    {
        var flood = _options.Flood;
        if (!flood.Enabled)
        {
            return;
        }

        while (true)
        {
            var now = DateTime.UtcNow;
            var elapsed = (now - _lastRefill).TotalSeconds;
            if (elapsed > 0)
            {
                _tokens = Math.Min(flood.BurstSize, _tokens + elapsed * flood.MessagesPerSecond);
                _lastRefill = now;
            }

            if (_tokens >= 1)
            {
                _tokens -= 1;
                if (flood.BytePenaltyMilliseconds > 0)
                {
                    var penalty = payloadLength / 100 * flood.BytePenaltyMilliseconds;
                    if (penalty > 0)
                    {
                        await Task.Delay(penalty, cancellationToken).ConfigureAwait(false);
                    }
                }

                return;
            }

            var deficit = 1 - _tokens;
            var waitSeconds = flood.MessagesPerSecond <= 0 ? 1 : deficit / flood.MessagesPerSecond;
            await Task.Delay(TimeSpan.FromSeconds(Math.Clamp(waitSeconds, 0.01, 10)), cancellationToken).ConfigureAwait(false);
        }
    }

    private async Task WriteLineAsync(string line, CancellationToken cancellationToken)
    {
        var stream = _stream;
        if (stream is null)
        {
            return;
        }

        var payload = _options.Encoding.Encode(line + "\r\n");
        await _writeLock.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            await stream.WriteAsync(payload, cancellationToken).ConfigureAwait(false);
            await stream.FlushAsync(cancellationToken).ConfigureAwait(false);
            RawLine?.Invoke(this, new RawLineEventArgs(line, true));
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private async Task KeepAliveLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            while (!cancellationToken.IsCancellationRequested)
            {
                await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
                var idle = DateTime.UtcNow - _lastActivity;

                if (_options.PingTimeout > TimeSpan.Zero && idle > _options.PingTimeout)
                {
                    Diagnostic?.Invoke(this, $"Ping timeout after {idle.TotalSeconds:F0}s, closing connection.");
                    await DisconnectAsync(null, expected: false).ConfigureAwait(false);
                    return;
                }

                if (_options.PingInterval > TimeSpan.Zero && idle > _options.PingInterval)
                {
                    await SendRawAsync(
                        $"PING :{DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()}",
                        SendPriority.Immediate,
                        cancellationToken).ConfigureAwait(false);
                }
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on disconnect.
        }
    }

    public Task SendAsync(IrcMessage message, SendPriority priority = SendPriority.Normal, CancellationToken cancellationToken = default) =>
        SendRawAsync(message.ToRawString(), priority, cancellationToken);

    public async Task SendRawAsync(string line, SendPriority priority = SendPriority.Normal, CancellationToken cancellationToken = default)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return;
        }

        line = line.Replace("\r", string.Empty, StringComparison.Ordinal)
                   .Replace("\n", string.Empty, StringComparison.Ordinal);

        line = TruncateToLimits(line);

        if (priority == SendPriority.Immediate)
        {
            await WriteLineAsync(line, cancellationToken).ConfigureAwait(false);
            return;
        }

        var item = new OutgoingLine(line, CountsAgainstFloodLimit: true);
        var writer = priority == SendPriority.High ? _priorityQueue.Writer : _normalQueue.Writer;
        await writer.WriteAsync(item, cancellationToken).ConfigureAwait(false);
    }

    private string TruncateToLimits(string line)
    {
        var encoding = _options.Encoding;
        string tagPart = string.Empty;
        var body = line;

        if (line.StartsWith('@'))
        {
            var space = line.IndexOf(' ');
            if (space > 0)
            {
                tagPart = line[..space];
                body = line[(space + 1)..];
            }
        }

        if (tagPart.Length > 0 && encoding.GetByteCount(tagPart) > _options.MaxTagBytes)
        {
            tagPart = Truncate(tagPart, _options.MaxTagBytes, encoding);
        }

        var maxBody = Math.Max(32, _options.MaxLineBytes - 2);
        if (encoding.GetByteCount(body) > maxBody)
        {
            body = Truncate(body, maxBody, encoding);
        }

        return tagPart.Length > 0 ? $"{tagPart} {body}" : body;

        static string Truncate(string value, int maxBytes, IrcTextEncoding encoding)
        {
            var parts = Text.EmojiSupport.SplitByUtf8Length(value, maxBytes);
            return parts.Count > 0 ? parts[0] : value;
        }
    }

    public Task DisconnectAsync(string? quitMessage = null, bool expected = true) =>
        DisconnectInternalAsync(quitMessage, expected);

    private async Task DisconnectInternalAsync(string? quitMessage, bool expected)
    {
        if (State is IrcConnectionState.Disconnected or IrcConnectionState.Disconnecting)
        {
            return;
        }

        SetState(IrcConnectionState.Disconnecting);

        if (!string.IsNullOrEmpty(quitMessage) && _stream is not null)
        {
            try
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                await WriteLineAsync($"QUIT :{quitMessage}", timeout.Token).ConfigureAwait(false);
            }
            catch
            {
                // Ignore errors while saying goodbye.
            }
        }

        try
        {
            _lifetime?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Already gone.
        }

        await CleanupAsync().ConfigureAwait(false);
        SetState(IrcConnectionState.Disconnected);
        Closed?.Invoke(this, new ConnectionClosedEventArgs(quitMessage, null, expected));
    }

    private async Task CleanupAsync()
    {
        try
        {
            if (_sslStream is not null)
            {
                await _sslStream.DisposeAsync().ConfigureAwait(false);
            }
            else if (_stream is not null)
            {
                await _stream.DisposeAsync().ConfigureAwait(false);
            }
        }
        catch
        {
            // Ignored.
        }

        _sslStream = null;
        _stream = null;

        try
        {
            _tcpClient?.Dispose();
        }
        catch
        {
            // Ignored.
        }

        _tcpClient = null;
    }

    private void SetState(IrcConnectionState state)
    {
        if (State == state)
        {
            return;
        }

        State = state;
        StateChanged?.Invoke(this, new ConnectionStateEventArgs(state));
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            _lifetime?.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // Ignored.
        }

        await CleanupAsync().ConfigureAwait(false);

        foreach (var task in new[] { _readLoop, _writeLoop, _keepAliveLoop })
        {
            if (task is null)
            {
                continue;
            }

            try
            {
                await task.WaitAsync(TimeSpan.FromSeconds(2)).ConfigureAwait(false);
            }
            catch
            {
                // Ignored.
            }
        }

        _lifetime?.Dispose();
        _writeLock.Dispose();
        _clientCertificate?.Dispose();
    }
}
