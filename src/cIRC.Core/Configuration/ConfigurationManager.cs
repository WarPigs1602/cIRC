using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CIrc.Core.Configuration;

/// <summary>
/// Loads, saves and watches the JSON configuration file.
/// </summary>
public sealed class ConfigurationManager : IDisposable
{
    public static readonly JsonSerializerOptions JsonOptions = new()
    {
        WriteIndented = true,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter() },
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        ReadCommentHandling = JsonCommentHandling.Skip,
        AllowTrailingCommas = true,
        PropertyNameCaseInsensitive = true,
    };

    private FileSystemWatcher? _watcher;
    private CancellationTokenSource? _debounce;
    private DateTime _lastWrite = DateTime.MinValue;

    public ConfigurationManager(string? path = null)
    {
        FilePath = path ?? GetDefaultConfigurationPath();
        Configuration = new ClientConfiguration { SourcePath = FilePath };
    }

    public string FilePath { get; }

    public ClientConfiguration Configuration { get; private set; }

    /// <summary>Raised after the configuration file changed on disk and was reloaded.</summary>
    public event EventHandler<ClientConfiguration>? Reloaded;

    public event EventHandler<string>? Error;

    public static string GetDataDirectory()
    {
        var root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        if (string.IsNullOrEmpty(root))
        {
            root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config");
        }

        return Path.Combine(root, "cIRC");
    }

    public static string GetDefaultConfigurationPath() => Path.Combine(GetDataDirectory(), "config.json");

    public static string GetLogDirectory() => Path.Combine(GetDataDirectory(), "logs");

    public static string GetScriptDirectory() => Path.Combine(GetDataDirectory(), "scripts");

    public static string GetPluginDirectory() => Path.Combine(GetDataDirectory(), "plugins");

    public static string GetStsPolicyPath() => Path.Combine(GetDataDirectory(), "sts-policies.json");

    /// <summary>
    /// Loads the configuration, creating a default file when none exists.
    /// </summary>
    public ClientConfiguration Load()
    {
        try
        {
            if (!File.Exists(FilePath))
            {
                Configuration = ClientConfiguration.CreateDefault();
                Configuration.SourcePath = FilePath;
                Save();
                return Configuration;
            }

            var json = File.ReadAllText(FilePath);
            var loaded = JsonSerializer.Deserialize<ClientConfiguration>(json, JsonOptions);
            if (loaded is null)
            {
                throw new InvalidDataException("The configuration file is empty.");
            }

            Migrate(loaded);
            loaded.SourcePath = FilePath;
            Configuration = loaded;
        }
        catch (Exception ex)
        {
            Error?.Invoke(this, $"Could not read {FilePath}: {ex.Message}");
            Configuration = ClientConfiguration.CreateDefault();
            Configuration.SourcePath = FilePath;
        }

        return Configuration;
    }

    private static void Migrate(ClientConfiguration configuration)
    {
        if (configuration.Version >= ClientConfiguration.CurrentVersion)
        {
            return;
        }

        // Future migrations are applied step by step here.
        configuration.Version = ClientConfiguration.CurrentVersion;
    }

    public void Save() => Save(Configuration);

    public void Save(ClientConfiguration configuration)
    {
        // Mark the write before touching the file. FileSystemWatcher events can be queued and
        // delivered as soon as File.Replace/File.Move completes, before this method returns.
        _lastWrite = DateTime.UtcNow;

        try
        {
            var directory = Path.GetDirectoryName(FilePath);
            if (!string.IsNullOrEmpty(directory))
            {
                Directory.CreateDirectory(directory);
            }

            var json = JsonSerializer.Serialize(configuration, JsonOptions);
            var temporary = FilePath + ".tmp";
            File.WriteAllText(temporary, json);

            if (File.Exists(FilePath))
            {
                File.Replace(temporary, FilePath, null);
            }
            else
            {
                File.Move(temporary, FilePath);
            }

            Configuration = configuration;
        }
        catch (Exception ex)
        {
            Error?.Invoke(this, $"Could not write {FilePath}: {ex.Message}");
        }
    }

    /// <summary>Starts watching the configuration file and reloads it when it changes.</summary>
    public void EnableHotReload()
    {
        if (_watcher is not null)
        {
            return;
        }

        var directory = Path.GetDirectoryName(FilePath);
        if (string.IsNullOrEmpty(directory) || !Directory.Exists(directory))
        {
            return;
        }

        _watcher = new FileSystemWatcher(directory, Path.GetFileName(FilePath))
        {
            NotifyFilter = NotifyFilters.LastWrite | NotifyFilters.FileName | NotifyFilters.Size,
            EnableRaisingEvents = true,
        };

        _watcher.Changed += OnFileChanged;
        _watcher.Created += OnFileChanged;
        _watcher.Renamed += OnFileChanged;
    }

    private void OnFileChanged(object sender, FileSystemEventArgs e)
    {
        // Ignore the notification triggered by our own Save().
        if ((DateTime.UtcNow - _lastWrite).TotalMilliseconds < 750)
        {
            return;
        }

        _debounce?.Cancel();
        _debounce?.Dispose();
        var cts = new CancellationTokenSource();
        _debounce = cts;

        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(400, cts.Token).ConfigureAwait(false);
                var configuration = Load();
                Reloaded?.Invoke(this, configuration);
            }
            catch (OperationCanceledException)
            {
                // Superseded by a newer change.
            }
        }, CancellationToken.None);
    }

    /// <summary>Creates a deep copy, used by the settings dialog for cancellable editing.</summary>
    public static ClientConfiguration Clone(ClientConfiguration configuration)
    {
        var json = JsonSerializer.Serialize(configuration, JsonOptions);
        return JsonSerializer.Deserialize<ClientConfiguration>(json, JsonOptions) ?? new ClientConfiguration();
    }

    public void Dispose()
    {
        _watcher?.Dispose();
        _watcher = null;
        _debounce?.Cancel();
        _debounce?.Dispose();
    }
}
