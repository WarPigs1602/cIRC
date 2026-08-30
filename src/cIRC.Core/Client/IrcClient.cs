using System.Globalization;
using System.Text;
using CIrc.Core.Capabilities;
using CIrc.Core.Irc;
using CIrc.Core.Net;
using CIrc.Core.Sasl;
using CIrc.Core.State;

namespace CIrc.Core.Client;

public enum IrcClientStatus
{
    Disconnected,
    Connecting,
    Registering,
    Connected,
    Reconnecting,
    Failed,
}

/// <summary>
/// A fully featured IRC client for a single network: transport, IRCv3.2 capability negotiation,
/// SASL authentication, state tracking and a high level command API.
/// </summary>
public sealed partial class IrcClient : IAsyncDisposable
{
    private readonly IrcClientOptions _options;
    private readonly StsPolicyStore? _stsStore;
    private readonly HashSet<string> _attemptedSaslMechanisms = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _reconnectGate = new();

    private IrcConnection? _connection;
    private SaslSession? _saslSession;
    private List<string> _serverSaslMechanisms = [];
    private CancellationTokenSource? _reconnectCts;
    private int _pendingCapRequests;
    private bool _capNegotiationActive;
    private bool _saslInProgress;
    private bool _saslCompleted;
    private int _nickAttempt;
    private int _reconnectAttempts;
    private bool _userRequestedDisconnect;
    private bool _stsUpgradePending;
    private int _disposed;
    private DateTimeOffset _lastInbound = DateTimeOffset.UtcNow;

    public IrcClient(IrcClientOptions options, StsPolicyStore? stsPolicyStore = null)
    {
        _options = options;
        _stsStore = stsPolicyStore;
        Id = Guid.NewGuid().ToString("N")[..8];
        ApplyStsPolicy();
    }

    public string Id { get; }

    public IrcClientOptions Options => _options;

    public IrcSessionState State { get; } = new();

    public IrcClientStatus Status { get; private set; } = IrcClientStatus.Disconnected;

    public string NetworkName => State.NetworkName ?? _options.NetworkName;

    public string Nickname => State.Nickname;

    public bool IsConnected => _connection?.IsConnected == true;

    /// <summary>Local TCP port this connection uses, needed to answer ident queries.</summary>
    public int? LocalPort => _connection?.LocalPort;

    public bool IsRegistered => State.IsRegistered;

    public bool IsTlsActive => _connection?.IsTlsActive == true;

    public string? TlsInformation => _connection is { IsTlsActive: true } c
        ? $"{c.TlsProtocol} / {c.TlsCipherSuite}"
        : null;

    public string? CertificateFingerprint => _connection?.RemoteCertificateFingerprint;

    public event EventHandler<IrcRawEventArgs>? RawLine;

    public event EventHandler<IrcMessageEventArgs>? MessageReceived;

    public event EventHandler<IrcNoticeOrMessageEventArgs>? ChatMessage;

    public event EventHandler<IrcChannelUserEventArgs>? UserJoined;

    public event EventHandler<IrcChannelUserEventArgs>? UserParted;

    public event EventHandler<IrcChannelUserEventArgs>? UserKicked;

    public event EventHandler<IrcQuitEventArgs>? UserQuit;

    public event EventHandler<IrcNickChangedEventArgs>? NickChanged;

    public event EventHandler<IrcModeChangedEventArgs>? ModeChanged;

    public event EventHandler<IrcTopicEventArgs>? TopicChanged;

    public event EventHandler<IrcChannelUserEventArgs>? ChannelJoined;

    public event EventHandler<IrcChannelUserEventArgs>? ChannelLeft;

    public event EventHandler<IrcChannel>? NamesSynchronised;

    public event EventHandler<IrcCapabilityEventArgs>? CapabilitiesChanged;

    public event EventHandler<SaslProgressEventArgs>? SaslProgress;

    public event EventHandler<IrcWhoisEventArgs>? WhoisReceived;

    public event EventHandler<StandardReplyEventArgs>? StandardReply;

    public event EventHandler<IrcNumericEventArgs>? NumericReceived;

    public event EventHandler<IrcMonitorEventArgs>? MonitorChanged;

    public event EventHandler<IrcInviteEventArgs>? InviteReceived;

    public event EventHandler<ChannelListEntryEventArgs>? ChannelListEntry;

    public event EventHandler<IrcConnectionEventArgs>? Connected;

    public event EventHandler<IrcConnectionEventArgs>? Registered;

    public event EventHandler<IrcConnectionEventArgs>? Disconnected;

    public event EventHandler<IrcConnectionEventArgs>? Diagnostic;

    public event EventHandler<IrcClientStatus>? StatusChanged;

    public event EventHandler<string>? MotdCompleted;

    public event EventHandler<IrcTypingEventArgs>? TypingNotification;

    public event EventHandler<IrcAwayEventArgs>? AwayChanged;

    private void SetStatus(IrcClientStatus status)
    {
        if (Status == status)
        {
            return;
        }

        Status = status;
        StatusChanged?.Invoke(this, status);
    }

    private void ApplyStsPolicy()
    {
        var policy = _stsStore?.Get(_options.Connection.Host);
        if (policy is null || policy.Port <= 0)
        {
            return;
        }

        if (!_options.Connection.UseTls || _options.Connection.Port != policy.Port)
        {
            Log($"Applying STS policy for {policy.Host}: TLS on port {policy.Port}.");
            _options.Connection.UseTls = true;
            _options.Connection.Port = policy.Port;
        }
    }

    public async Task ConnectAsync(CancellationToken cancellationToken = default)
    {
        if (Status is IrcClientStatus.Connecting or IrcClientStatus.Registering or IrcClientStatus.Connected)
        {
            return;
        }

        _userRequestedDisconnect = false;
        CancelReconnect();
        ApplyStsPolicy();
        SetStatus(IrcClientStatus.Connecting);

        State.PrepareForReconnect();
        _attemptedSaslMechanisms.Clear();
        _serverSaslMechanisms = [];
        _saslSession = null;
        _saslInProgress = false;
        _saslCompleted = false;
        _capNegotiationActive = false;
        _pendingCapRequests = 0;
        _nickAttempt = 0;
        _stsUpgradePending = false;

        var connection = new IrcConnection(_options.Connection);
        connection.MessageReceived += OnConnectionMessage;
        connection.RawLine += OnConnectionRawLine;
        connection.Closed += OnConnectionClosed;
        connection.Diagnostic += (_, message) => Log(message);
        _connection = connection;

        try
        {
            await connection.ConnectAsync(cancellationToken).ConfigureAwait(false);
            State.ConnectedAt = DateTimeOffset.Now;
            Connected?.Invoke(this, new IrcConnectionEventArgs(NetworkName, $"Connected to {_options.Connection.Host}:{_options.Connection.Port}"));
            SetStatus(IrcClientStatus.Registering);
            await BeginRegistrationAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            SetStatus(IrcClientStatus.Failed);
            Disconnected?.Invoke(this, new IrcConnectionEventArgs(NetworkName, ex.Message, ex));
            ScheduleReconnect();
        }
    }

    private async Task BeginRegistrationAsync()
    {
        _capNegotiationActive = true;
        await SendRawAsync("CAP LS 302", SendPriority.Immediate).ConfigureAwait(false);

        if (!string.IsNullOrEmpty(_options.ServerPassword))
        {
            await SendRawAsync($"PASS {_options.ServerPassword}", SendPriority.Immediate).ConfigureAwait(false);
        }

        State.Nickname = _options.Nickname;
        await SendRawAsync($"NICK {_options.Nickname}", SendPriority.Immediate).ConfigureAwait(false);
        await SendRawAsync($"USER {_options.UserName} 0 * :{_options.RealName}", SendPriority.Immediate).ConfigureAwait(false);
    }

    public async Task DisconnectAsync(string? quitMessage = null, bool reconnect = false)
    {
        _userRequestedDisconnect = !reconnect;
        if (!reconnect)
        {
            CancelReconnect();
        }

        var connection = _connection;
        if (connection is null)
        {
            SetStatus(IrcClientStatus.Disconnected);
            return;
        }

        await connection.DisconnectAsync(quitMessage ?? _options.QuitMessage).ConfigureAwait(false);
    }

    /// <summary>Disconnects and connects again, keeping the channel list.</summary>
    public async Task ReconnectAsync(string? quitMessage = null)
    {
        await DisconnectAsync(quitMessage ?? "Reconnecting", reconnect: true).ConfigureAwait(false);
        await Task.Delay(500).ConfigureAwait(false);
        await ConnectAsync().ConfigureAwait(false);
    }

    private void OnConnectionRawLine(object? sender, RawLineEventArgs e)
    {
        if (!e.Outgoing)
        {
            _lastInbound = DateTimeOffset.UtcNow;
        }

        RawLine?.Invoke(this, new IrcRawEventArgs(e.Line, e.Outgoing));
    }

    private void OnConnectionClosed(object? sender, ConnectionClosedEventArgs e)
    {
        var wasRegistered = State.IsRegistered;
        State.IsRegistered = false;
        _saslInProgress = false;
        _capNegotiationActive = false;

        SetStatus(IrcClientStatus.Disconnected);
        Disconnected?.Invoke(this, new IrcConnectionEventArgs(NetworkName, e.Reason, e.Error));

        if (_stsUpgradePending)
        {
            _stsUpgradePending = false;
            Log("Reconnecting with TLS as requested by the STS policy.");
            _ = Task.Run(async () =>
            {
                await Task.Delay(500).ConfigureAwait(false);
                await ConnectAsync().ConfigureAwait(false);
            });
            return;
        }

        if (!_userRequestedDisconnect && _options.Reconnect.Enabled)
        {
            ScheduleReconnect(wasRegistered);
        }
    }

    private void ScheduleReconnect(bool resetAttempts = false)
    {
        lock (_reconnectGate)
        {
            if (_reconnectCts is not null)
            {
                return;
            }

            if (resetAttempts)
            {
                _reconnectAttempts = 0;
            }

            if (_options.Reconnect.MaxAttempts > 0 && _reconnectAttempts >= _options.Reconnect.MaxAttempts)
            {
                Log("Giving up: the maximum number of reconnect attempts has been reached.");
                SetStatus(IrcClientStatus.Failed);
                return;
            }

            _reconnectAttempts++;
            var delaySeconds = _options.Reconnect.InitialDelay.TotalSeconds *
                               Math.Pow(_options.Reconnect.BackoffMultiplier, _reconnectAttempts - 1);
            var jitter = Random.Shared.NextDouble() * _options.Reconnect.Jitter.TotalSeconds;
            var delay = TimeSpan.FromSeconds(Math.Min(delaySeconds + jitter, _options.Reconnect.MaxDelay.TotalSeconds));

            var cts = new CancellationTokenSource();
            _reconnectCts = cts;
            SetStatus(IrcClientStatus.Reconnecting);
            Log($"Reconnecting in {delay.TotalSeconds:F0}s (attempt {_reconnectAttempts}).");

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(delay, cts.Token).ConfigureAwait(false);
                    lock (_reconnectGate)
                    {
                        _reconnectCts = null;
                    }

                    await ConnectAsync(cts.Token).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    // Reconnect cancelled.
                }
            }, CancellationToken.None);
        }
    }

    private void CancelReconnect()
    {
        lock (_reconnectGate)
        {
            _reconnectCts?.Cancel();
            _reconnectCts?.Dispose();
            _reconnectCts = null;
        }
    }

    private void Log(string message) =>
        Diagnostic?.Invoke(this, new IrcConnectionEventArgs(NetworkName, message));

    private void OnConnectionMessage(object? sender, IrcMessageEventArgs e)
    {
        try
        {
            HandleMessage(e.Message);
        }
        catch (Exception ex)
        {
            Log($"Error while handling {e.Message.Command}: {ex.Message}");
        }

        MessageReceived?.Invoke(this, e);
    }

    // ---------------------------------------------------------------------------------------
    // Capability negotiation
    // ---------------------------------------------------------------------------------------

    private void HandleCapability(IrcMessage message)
    {
        var subCommand = message.GetParameter(1).ToUpperInvariant();
        var hasContinuation = message.Parameters.Count > 3 && message.GetParameter(2) == "*";
        var list = message.Trailing;

        switch (subCommand)
        {
            case "LS":
                State.Capabilities.AddAvailable(list);
                if (!hasContinuation)
                {
                    CapabilitiesChanged?.Invoke(this, new IrcCapabilityEventArgs(State.Capabilities, "LS", SplitCaps(list)));
                    _ = ProcessCapabilityListAsync(initial: true);
                }

                break;

            case "LIST":
                State.Capabilities.Acknowledge(list);
                CapabilitiesChanged?.Invoke(this, new IrcCapabilityEventArgs(State.Capabilities, "LIST", SplitCaps(list)));
                break;

            case "ACK":
                State.Capabilities.Acknowledge(list);
                CapabilitiesChanged?.Invoke(this, new IrcCapabilityEventArgs(State.Capabilities, "ACK", SplitCaps(list)));
                DecrementPendingCapRequests();

                if (State.Capabilities.IsEnabled(CapabilityNames.Sasl) && _options.Sasl.Enabled && !_saslInProgress && !_saslCompleted)
                {
                    _ = StartSaslAsync();
                }
                else
                {
                    _ = TryFinishCapabilityNegotiationAsync();
                }

                break;

            case "NAK":
                State.Capabilities.Deny(list);
                CapabilitiesChanged?.Invoke(this, new IrcCapabilityEventArgs(State.Capabilities, "NAK", SplitCaps(list)));
                Log($"Server refused capabilities: {list}");
                DecrementPendingCapRequests();
                _ = TryFinishCapabilityNegotiationAsync();
                break;

            case "NEW":
                State.Capabilities.AddAvailable(list);
                CapabilitiesChanged?.Invoke(this, new IrcCapabilityEventArgs(State.Capabilities, "NEW", SplitCaps(list)));
                _ = ProcessCapabilityListAsync(initial: false);
                break;

            case "DEL":
                State.Capabilities.RemoveAvailable(list);
                CapabilitiesChanged?.Invoke(this, new IrcCapabilityEventArgs(State.Capabilities, "DEL", SplitCaps(list)));
                break;
        }
    }

    private static IReadOnlyList<string> SplitCaps(string list) =>
        [.. list.Split(' ', StringSplitOptions.RemoveEmptyEntries)];

    private async Task ProcessCapabilityListAsync(bool initial)
    {
        if (initial)
        {
            HandleStsCapability();
        }

        var wanted = new List<string>(CapabilityNames.Default);
        foreach (var capability in _options.AdditionalCapabilities)
        {
            if (!wanted.Contains(capability, StringComparer.OrdinalIgnoreCase))
            {
                wanted.Add(capability);
            }
        }

        if (_options.Sasl.Enabled && !_saslCompleted)
        {
            wanted.Insert(0, CapabilityNames.Sasl);
        }

        var requests = State.Capabilities.ComputeRequests(wanted, _options.DisabledCapabilities);

        if (requests.Count == 0)
        {
            if (initial)
            {
                await TryFinishCapabilityNegotiationAsync(force: true).ConfigureAwait(false);
            }

            return;
        }

        State.Capabilities.MarkRequested(requests);
        var chunks = CapabilitySet.ChunkRequests(requests).ToList();
        _pendingCapRequests += chunks.Count;

        foreach (var chunk in chunks)
        {
            await SendRawAsync($"CAP REQ :{chunk}", SendPriority.Immediate).ConfigureAwait(false);
        }
    }

    private void HandleStsCapability()
    {
        if (_stsStore is null || !State.Capabilities.IsAvailable(CapabilityNames.Sts))
        {
            return;
        }

        var value = State.Capabilities.GetValue(CapabilityNames.Sts);
        var overTls = _connection?.IsTlsActive == true;
        var policy = StsPolicy.Parse(_options.Connection.Host, value, overTls);
        if (policy is null)
        {
            return;
        }

        if (overTls)
        {
            _stsStore.Store(policy);
            Log($"Stored STS policy: TLS port {policy.Port}, valid for {policy.Duration}s.");
            return;
        }

        // Plain text connection: upgrade by reconnecting to the advertised TLS port.
        Log($"STS requires TLS on port {policy.Port}; reconnecting.");
        _options.Connection.UseTls = true;
        _options.Connection.Port = policy.Port;
        _stsUpgradePending = true;
        _ = _connection?.DisconnectAsync("Upgrading to TLS (STS)");
    }

    private void DecrementPendingCapRequests()
    {
        if (_pendingCapRequests > 0)
        {
            _pendingCapRequests--;
        }
    }

    private async Task TryFinishCapabilityNegotiationAsync(bool force = false)
    {
        if (!_capNegotiationActive || State.IsRegistered)
        {
            return;
        }

        if (!force && (_pendingCapRequests > 0 || _saslInProgress))
        {
            return;
        }

        _capNegotiationActive = false;
        await SendRawAsync("CAP END", SendPriority.Immediate).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------------------------------
    // SASL
    // ---------------------------------------------------------------------------------------

    private SaslCredentials BuildSaslCredentials() => new()
    {
        Username = string.IsNullOrEmpty(_options.Sasl.Username) ? _options.Nickname : _options.Sasl.Username,
        Password = _options.Sasl.Password,
        AuthorizationId = _options.Sasl.AuthorizationId,
        HasClientCertificate = _connection?.HasClientCertificate == true ||
                               !string.IsNullOrEmpty(_options.Connection.ClientCertificatePath),
    };

    private async Task StartSaslAsync()
    {
        var credentials = BuildSaslCredentials();

        // Mechanisms are taken from the IRCv3.2 sasl capability value, or from RPL_SASLMECHS.
        var advertised = _serverSaslMechanisms.Count > 0
            ? _serverSaslMechanisms
            : State.Capabilities.GetSaslMechanisms();

        var mechanism = SaslMechanismSelector.Select(
            advertised,
            _options.Sasl.Mechanisms,
            credentials,
            _attemptedSaslMechanisms);

        if (mechanism is null)
        {
            var reason = advertised.Count > 0
                ? $"No usable SASL mechanism (server offers: {string.Join(", ", advertised)})."
                : "No usable SASL mechanism for the configured credentials.";
            SaslProgress?.Invoke(this, new SaslProgressEventArgs(string.Empty, false, reason, advertised));
            await FinishSaslAsync(success: false, reason).ConfigureAwait(false);
            return;
        }

        var instance = SaslMechanismSelector.Create(mechanism, credentials);
        if (instance is null)
        {
            await FinishSaslAsync(success: false, $"Mechanism {mechanism} is not implemented.").ConfigureAwait(false);
            return;
        }

        _attemptedSaslMechanisms.Add(mechanism);
        _saslSession = new SaslSession(instance);
        _saslInProgress = true;

        Log($"Starting SASL authentication using {mechanism}" +
            (advertised.Count > 0 ? $" (advertised: {string.Join(",", advertised)})" : string.Empty));
        SaslProgress?.Invoke(this, new SaslProgressEventArgs(mechanism, false, "Authenticating", advertised));

        await SendRawAsync($"AUTHENTICATE {mechanism}", SendPriority.Immediate).ConfigureAwait(false);
    }

    private async Task HandleAuthenticateAsync(IrcMessage message)
    {
        var session = _saslSession;
        if (session is null)
        {
            return;
        }

        var payload = message.Parameters.Count > 0 ? message.GetParameter(0) : "+";
        var responses = session.HandleChallenge(payload);

        foreach (var response in responses)
        {
            await SendRawAsync($"AUTHENTICATE {response}", SendPriority.Immediate).ConfigureAwait(false);
        }

        if (session.Error is not null)
        {
            Log($"SASL error: {session.Error}");
            await HandleSaslFailureAsync(session.Error).ConfigureAwait(false);
        }
    }

    private async Task HandleSaslNumericAsync(IrcMessage message)
    {
        switch (message.Numeric)
        {
            case IrcNumerics.RPL_LOGGEDIN:
                State.Account = message.GetParameter(2);
                Log($"Logged in as {State.Account}.");
                break;

            case IrcNumerics.RPL_LOGGEDOUT:
                State.Account = null;
                break;

            case IrcNumerics.RPL_SASLSUCCESS:
                _saslSession?.MarkSucceeded();
                _saslCompleted = true;
                SaslProgress?.Invoke(this, new SaslProgressEventArgs(
                    _saslSession?.MechanismName ?? string.Empty,
                    true,
                    message.Trailing,
                    _serverSaslMechanisms));
                await FinishSaslAsync(success: true, message.Trailing).ConfigureAwait(false);
                break;

            case IrcNumerics.RPL_SASLMECHS:
                _serverSaslMechanisms = [.. message.GetParameter(1)
                    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                    .Select(static m => m.ToUpperInvariant())];
                Log($"Server advertises SASL mechanisms: {string.Join(", ", _serverSaslMechanisms)}");
                break;

            case IrcNumerics.ERR_SASLALREADY:
                _saslCompleted = true;
                await FinishSaslAsync(success: true, message.Trailing).ConfigureAwait(false);
                break;

            case IrcNumerics.ERR_NICKLOCKED:
            case IrcNumerics.ERR_SASLFAIL:
            case IrcNumerics.ERR_SASLTOOLONG:
            case IrcNumerics.ERR_SASLABORTED:
                await HandleSaslFailureAsync(message.Trailing).ConfigureAwait(false);
                break;
        }
    }

    private async Task HandleSaslFailureAsync(string? reason)
    {
        _saslSession?.Fail(reason ?? "SASL authentication failed");
        _saslSession = null;

        SaslProgress?.Invoke(this, new SaslProgressEventArgs(
            string.Empty,
            false,
            reason,
            _serverSaslMechanisms.Count > 0 ? _serverSaslMechanisms : State.Capabilities.GetSaslMechanisms()));

        if (_options.Sasl.FallbackToNextMechanism)
        {
            var credentials = BuildSaslCredentials();
            var advertised = _serverSaslMechanisms.Count > 0
                ? _serverSaslMechanisms
                : State.Capabilities.GetSaslMechanisms();

            var next = SaslMechanismSelector.Select(advertised, _options.Sasl.Mechanisms, credentials, _attemptedSaslMechanisms);
            if (next is not null)
            {
                Log($"SASL failed ({reason}); trying {next}.");
                await StartSaslAsync().ConfigureAwait(false);
                return;
            }
        }

        await FinishSaslAsync(success: false, reason).ConfigureAwait(false);
    }

    private async Task FinishSaslAsync(bool success, string? message)
    {
        _saslInProgress = false;

        if (!success && _options.Sasl.RequireSuccess && !State.IsRegistered)
        {
            Log($"Aborting connection because SASL authentication failed: {message}");
            _userRequestedDisconnect = false;
            await SendRawAsync("CAP END", SendPriority.Immediate).ConfigureAwait(false);
            await DisconnectAsync("SASL authentication failed", reconnect: false).ConfigureAwait(false);
            SetStatus(IrcClientStatus.Failed);
            return;
        }

        await TryFinishCapabilityNegotiationAsync().ConfigureAwait(false);
    }

    // ---------------------------------------------------------------------------------------
    // Registration completion
    // ---------------------------------------------------------------------------------------

    private async Task CompleteRegistrationAsync(IrcMessage welcome)
    {
        State.IsRegistered = true;
        State.RegisteredAt = DateTimeOffset.Now;
        State.Nickname = welcome.GetParameter(0);
        _reconnectAttempts = 0;
        SetStatus(IrcClientStatus.Connected);

        if (!string.IsNullOrWhiteSpace(_options.UserModesOnConnect))
        {
            await SendRawAsync($"MODE {State.Nickname} {_options.UserModesOnConnect}").ConfigureAwait(false);
        }

        // Perform commands must run before the auto-join channels are entered.
        foreach (var command in _options.PerformCommands)
        {
            if (!string.IsNullOrWhiteSpace(command))
            {
                var expanded = ExpandPerformCommand(command);
                if (!string.IsNullOrWhiteSpace(expanded))
                {
                    await SendRawAsync(expanded.TrimStart('/')).ConfigureAwait(false);
                    await Task.Delay(TimeSpan.FromMilliseconds(250)).ConfigureAwait(false);
                }
            }
        }

        if (_options.UseMonitor && _options.MonitorNicks.Count > 0)
        {
            await MonitorAddAsync(_options.MonitorNicks).ConfigureAwait(false);
        }

        // Wait for the server burst to settle before auto-joining so we don't flood/join mid-MOTD.
        if (_options.AutoJoinQuietDelay > TimeSpan.Zero)
        {
            await WaitForServerQuietAsync(_options.AutoJoinQuietDelay).ConfigureAwait(false);
        }

        foreach (var channel in _options.AutoJoinChannels)
        {
            if (string.IsNullOrWhiteSpace(channel.Name))
            {
                continue;
            }

            if (channel.Delay > 0)
            {
                await Task.Delay(channel.Delay).ConfigureAwait(false);
            }

            await JoinAsync(channel.Name, channel.Key).ConfigureAwait(false);
        }

        // Raised last so listeners (scripts, UI) never auto-join before the perform commands ran.
        Registered?.Invoke(this, new IrcConnectionEventArgs(NetworkName, welcome.Trailing));
    }

    /// <summary>
    /// Blocks until no inbound traffic has been seen for <paramref name="quiet"/>, so the initial
    /// server burst (MOTD, bans, …) has settled before channels are auto-joined. Aborts early when
    /// the connection drops or after a safety cap to avoid hanging forever.
    /// </summary>
    private async Task WaitForServerQuietAsync(TimeSpan quiet)
    {
        var poll = TimeSpan.FromMilliseconds(100);
        var deadline = DateTimeOffset.UtcNow + quiet + TimeSpan.FromSeconds(30);

        while (DateTimeOffset.UtcNow - _lastInbound < quiet)
        {
            if (!State.IsRegistered || DateTimeOffset.UtcNow > deadline)
            {
                return;
            }

            await Task.Delay(poll).ConfigureAwait(false);
        }
    }

    /// <summary>
    /// Expands scripting placeholders in a perform command: <c>$nick</c>/<c>$me</c> (own nick),
    /// <c>$network</c>, <c>$username</c> and <c>$realname</c>. Other text is left untouched.
    /// </summary>
    private string ExpandPerformCommand(string command)
    {
        var result = new StringBuilder(command);
        result.Replace("$me", State.Nickname);
        result.Replace("$nick", State.Nickname);
        result.Replace("$network", NetworkName);
        result.Replace("$username", _options.UserName);
        result.Replace("$realname", _options.RealName);
        return result.ToString().Trim();
    }

    private async Task HandleNicknameInUseAsync(IrcMessage message)
    {
        if (State.IsRegistered)
        {
            return;
        }

        string candidate;
        if (_nickAttempt < _options.AlternateNicknames.Count)
        {
            candidate = _options.AlternateNicknames[_nickAttempt];
        }
        else
        {
            var suffix = _nickAttempt - _options.AlternateNicknames.Count + 1;
            candidate = _options.Nickname + new string('_', Math.Min(suffix, 3));
            if (suffix > 3)
            {
                candidate = _options.Nickname[..Math.Min(_options.Nickname.Length, 6)] +
                            Random.Shared.Next(100, 999).ToString(CultureInfo.InvariantCulture);
            }
        }

        _nickAttempt++;
        if (_nickAttempt > 10)
        {
            Log("Unable to find a free nickname.");
            return;
        }

        Log($"Nickname in use ({message.GetParameter(1)}), trying {candidate}.");
        State.Nickname = candidate;
        await SendRawAsync($"NICK {candidate}", SendPriority.Immediate).ConfigureAwait(false);
    }

    public async ValueTask DisposeAsync()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        CancelReconnect();

        if (_connection is not null)
        {
            await _connection.DisposeAsync().ConfigureAwait(false);
            _connection = null;
        }
    }
}
