using CIrc.Core.Irc;

namespace CIrc.Core.Capabilities;

/// <summary>
/// An open IRCv3 batch.
/// </summary>
public sealed class IrcBatch(string reference, string type, IReadOnlyList<string> parameters, string? parent)
{
    public string Reference { get; } = reference;

    public string Type { get; } = type;

    public IReadOnlyList<string> Parameters { get; } = parameters;

    public string? Parent { get; } = parent;

    public List<IrcMessage> Messages { get; } = [];

    public DateTimeOffset Started { get; } = DateTimeOffset.UtcNow;

    public bool IsNetSplit => Type.Equals("netsplit", StringComparison.OrdinalIgnoreCase);

    public bool IsNetJoin => Type.Equals("netjoin", StringComparison.OrdinalIgnoreCase);

    public bool IsChatHistory => Type.Equals("chathistory", StringComparison.OrdinalIgnoreCase) ||
                                 Type.Equals("draft/chathistory", StringComparison.OrdinalIgnoreCase);

    public bool IsMultiline => Type.Equals("draft/multiline", StringComparison.OrdinalIgnoreCase) ||
                               Type.Equals("multiline", StringComparison.OrdinalIgnoreCase);

    public string? Target => Parameters.Count > 0 ? Parameters[0] : null;
}

/// <summary>
/// Tracks open batches and collects their messages so consumers can process them as a unit
/// (netsplit folding, chat history playback, multiline messages).
/// </summary>
public sealed class BatchTracker
{
    private readonly Dictionary<string, IrcBatch> _batches = new(StringComparer.Ordinal);

    public IReadOnlyDictionary<string, IrcBatch> Open => _batches;

    public event EventHandler<IrcBatch>? BatchStarted;

    public event EventHandler<IrcBatch>? BatchEnded;

    /// <summary>
    /// Handles a BATCH command. Returns the batch that has just been closed, if any.
    /// </summary>
    public IrcBatch? HandleBatchCommand(IrcMessage message)
    {
        var token = message.GetParameter(0);
        if (token.Length < 2)
        {
            return null;
        }

        var reference = token[1..];
        if (token[0] == '+')
        {
            var type = message.GetParameter(1);
            var parameters = message.Parameters.Skip(2).ToArray();
            var batch = new IrcBatch(reference, type, parameters, message.Batch);
            _batches[reference] = batch;
            BatchStarted?.Invoke(this, batch);
            return null;
        }

        if (token[0] == '-' && _batches.Remove(reference, out var closed))
        {
            BatchEnded?.Invoke(this, closed);
            return closed;
        }

        return null;
    }

    /// <summary>
    /// Associates a message with its batch. Returns true when the message belongs to an open
    /// batch and was buffered.
    /// </summary>
    public bool TryCollect(IrcMessage message, out IrcBatch? batch)
    {
        batch = null;
        var reference = message.Batch;
        if (string.IsNullOrEmpty(reference) || !_batches.TryGetValue(reference, out var open))
        {
            return false;
        }

        open.Messages.Add(message);
        batch = open;
        return true;
    }

    public IrcBatch? Find(string? reference) =>
        reference is not null && _batches.TryGetValue(reference, out var batch) ? batch : null;

    public void Clear() => _batches.Clear();
}

/// <summary>
/// Issues labels for the IRCv3 labeled-response capability and correlates replies.
/// </summary>
public sealed class LabelTracker
{
    private readonly Dictionary<string, PendingLabel> _pending = new(StringComparer.Ordinal);
    private readonly Lock _gate = new();
    private long _counter;

    private sealed class PendingLabel(string label)
    {
        public string Label { get; } = label;

        public List<IrcMessage> Messages { get; } = [];

        public TaskCompletionSource<IReadOnlyList<IrcMessage>> Completion { get; } =
            new(TaskCreationOptions.RunContinuationsAsynchronously);
    }

    public string CreateLabel()
    {
        var value = Interlocked.Increment(ref _counter);
        return $"cIRC{value:X}";
    }

    /// <summary>
    /// Registers a label and returns a task that completes when the labelled response arrives.
    /// </summary>
    public Task<IReadOnlyList<IrcMessage>> RegisterAsync(string label, TimeSpan timeout, CancellationToken cancellationToken = default)
    {
        PendingLabel pending;
        lock (_gate)
        {
            pending = new PendingLabel(label);
            _pending[label] = pending;
        }

        if (timeout > TimeSpan.Zero)
        {
            _ = Task.Delay(timeout, cancellationToken).ContinueWith(_ =>
            {
                lock (_gate)
                {
                    if (_pending.Remove(label))
                    {
                        pending.Completion.TrySetResult(pending.Messages);
                    }
                }
            }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }

        return pending.Completion.Task;
    }

    /// <summary>
    /// Feeds a message that carries a label. Returns true when the label is known.
    /// </summary>
    public bool TryHandle(IrcMessage message, bool isBatchEnd = false)
    {
        var label = message.Label;
        if (string.IsNullOrEmpty(label))
        {
            return false;
        }

        lock (_gate)
        {
            if (!_pending.TryGetValue(label, out var pending))
            {
                return false;
            }

            pending.Messages.Add(message);

            var isSingleResponse = !message.Command.Equals(IrcCommands.Batch, StringComparison.OrdinalIgnoreCase);
            if (isBatchEnd || isSingleResponse)
            {
                _pending.Remove(label);
                pending.Completion.TrySetResult(pending.Messages);
            }

            return true;
        }
    }

    public void Clear()
    {
        lock (_gate)
        {
            foreach (var pending in _pending.Values)
            {
                pending.Completion.TrySetResult(pending.Messages);
            }

            _pending.Clear();
        }
    }
}
