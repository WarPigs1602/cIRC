using System.Text;
using CIrc.Core.Configuration;
using CIrc.Core.Formatting;

namespace CIrc.Core.Logging;

/// <summary>
/// Writes chat and raw protocol logs to disk, one file per network and target.
/// </summary>
public sealed class ChatLogger(LoggingConfiguration configuration) : IDisposable
{
    private readonly Dictionary<string, StreamWriter> _writers = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _gate = new();

    public LoggingConfiguration Configuration { get; set; } = configuration;

    public string Directory =>
        string.IsNullOrWhiteSpace(Configuration.Directory) ? ConfigurationManager.GetLogDirectory() : Configuration.Directory;

    public event EventHandler<string>? Error;

    public void ApplyConfiguration(LoggingConfiguration configuration)
    {
        lock (_gate)
        {
            foreach (var writer in _writers.Values)
            {
                writer.Dispose();
            }

            _writers.Clear();
            Configuration = configuration;
        }
    }

    public void Log(string network, string? target, string text)
    {
        if (!Configuration.Enabled)
        {
            return;
        }

        var line = Configuration.StripFormatting ? IrcFormatting.Strip(text) : text;
        var timestamp = DateTime.Now.ToString(Configuration.TimestampFormat);
        Write(GetKey(network, target), $"[{timestamp}] {line}");
    }

    public void LogRaw(string network, string line, bool outgoing)
    {
        if (!Configuration.Enabled || !Configuration.LogRawTraffic)
        {
            return;
        }

        var timestamp = DateTime.Now.ToString(Configuration.TimestampFormat);
        Write(GetKey(network, "raw"), $"[{timestamp}] {(outgoing ? ">>" : "<<")} {line}");
    }

    private string GetKey(string network, string? target) =>
        Configuration.SeparateFilePerTarget && !string.IsNullOrEmpty(target)
            ? Path.Combine(Sanitise(network), Sanitise(target))
            : Sanitise(network);

    private static string Sanitise(string value)
    {
        var builder = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            builder.Append(Path.GetInvalidFileNameChars().Contains(c) ? '_' : c);
        }

        var result = builder.ToString().Trim();
        return result.Length == 0 ? "default" : result;
    }

    public string GetLogPath(string network, string? target) =>
        Path.Combine(Directory, GetKey(network, target) + ".log");

    private void Write(string key, string line)
    {
        lock (_gate)
        {
            try
            {
                var writer = GetWriter(key);
                writer.WriteLine(line);
            }
            catch (Exception ex)
            {
                Error?.Invoke(this, ex.Message);
            }
        }
    }

    private StreamWriter GetWriter(string key)
    {
        if (_writers.TryGetValue(key, out var writer))
        {
            if (Configuration.MaxFileSizeMegabytes > 0 &&
                writer.BaseStream.Length > Configuration.MaxFileSizeMegabytes * 1024L * 1024L)
            {
                writer.Dispose();
                _writers.Remove(key);
                Rotate(key);
            }
            else
            {
                return writer;
            }
        }

        var path = Path.Combine(Directory, key + ".log");
        var directory = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(directory))
        {
            System.IO.Directory.CreateDirectory(directory);
        }

        var stream = new FileStream(path, FileMode.Append, FileAccess.Write, FileShare.Read);
        writer = new StreamWriter(stream, new UTF8Encoding(false)) { AutoFlush = true };
        _writers[key] = writer;
        return writer;
    }

    private void Rotate(string key)
    {
        try
        {
            var path = Path.Combine(Directory, key + ".log");
            if (!File.Exists(path))
            {
                return;
            }

            for (var index = Configuration.RetainedFiles; index >= 1; index--)
            {
                var older = $"{path}.{index}";
                var newer = index == 1 ? path : $"{path}.{index - 1}";
                if (File.Exists(older) && index == Configuration.RetainedFiles)
                {
                    File.Delete(older);
                }
                else if (File.Exists(newer))
                {
                    File.Move(newer, older, overwrite: true);
                }
            }
        }
        catch (Exception ex)
        {
            Error?.Invoke(this, ex.Message);
        }
    }

    /// <summary>Reads the last lines of a log file, used to restore scrollback.</summary>
    public IReadOnlyList<string> ReadTail(string network, string? target, int lines)
    {
        var path = GetLogPath(network, target);
        if (!File.Exists(path) || lines <= 0)
        {
            return [];
        }

        try
        {
            var buffer = new LinkedList<string>();
            using var reader = new StreamReader(new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite));
            while (reader.ReadLine() is { } line)
            {
                buffer.AddLast(line);
                if (buffer.Count > lines)
                {
                    buffer.RemoveFirst();
                }
            }

            return [.. buffer];
        }
        catch (Exception ex)
        {
            Error?.Invoke(this, ex.Message);
            return [];
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            foreach (var writer in _writers.Values)
            {
                try
                {
                    writer.Dispose();
                }
                catch (Exception)
                {
                    // Ignored.
                }
            }

            _writers.Clear();
        }
    }
}
