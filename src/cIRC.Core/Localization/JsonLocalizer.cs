using System.Collections.Concurrent;
using System.ComponentModel;
using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace CIrc.Core.Localization;

public sealed record LanguageInfo(string Code, string NativeName, string EnglishName);

/// <summary>
/// Translation lookup with runtime language switching.
/// </summary>
public interface ILocalizer
{
    string Language { get; }

    IReadOnlyList<LanguageInfo> AvailableLanguages { get; }

    event EventHandler<string>? LanguageChanged;

    /// <summary>Returns the translation for the key, or the key itself when it is unknown.</summary>
    string this[string key] { get; }

    string Get(string key);

    /// <summary>Translation with positional placeholders (<c>{0}</c>, <c>{1}</c>, ...).</summary>
    string Format(string key, params object?[] arguments);

    /// <summary>Translation with named placeholders (<c>{nick}</c>).</summary>
    string Format(string key, IReadOnlyDictionary<string, object?> values);

    /// <summary>
    /// Plural aware lookup. Uses <c>key.one</c> for a count of one and <c>key.other</c> otherwise.
    /// </summary>
    string Plural(string key, int count, params object?[] arguments);

    bool TryGet(string key, out string value);

    void SetLanguage(string code);
}

/// <summary>
/// Localizer backed by JSON resources embedded in the assembly. External files placed in
/// <c>&lt;data&gt;/lang/&lt;code&gt;.json</c> override individual keys, which lets users add or fix
/// translations without rebuilding.
/// </summary>
public sealed class JsonLocalizer : ILocalizer, INotifyPropertyChanged
{
    private static readonly LanguageInfo[] Languages =
    [
        new("en", "English", "English"),
        new("de", "Deutsch", "German"),
    ];

    private readonly ConcurrentDictionary<string, Dictionary<string, string>> _cache = new(StringComparer.OrdinalIgnoreCase);
    private readonly string? _overrideDirectory;
    private Dictionary<string, string> _current = [];
    private Dictionary<string, string> _fallback = [];

    public JsonLocalizer(string? language = null, string? overrideDirectory = null)
    {
        _overrideDirectory = overrideDirectory;
        _fallback = LoadLanguage("en");
        SetLanguage(language ?? "system");
    }

    public static JsonLocalizer Instance { get; } = new();

    public string Language { get; private set; } = "en";

    public IReadOnlyList<LanguageInfo> AvailableLanguages => Languages;

    public event EventHandler<string>? LanguageChanged;

    public event PropertyChangedEventHandler? PropertyChanged;

    public string this[string key] => Get(key);

    /// <summary>Resolves <c>system</c> to a supported language code.</summary>
    public static string ResolveLanguage(string? code)
    {
        if (string.IsNullOrWhiteSpace(code) || code.Equals("system", StringComparison.OrdinalIgnoreCase) ||
            code.Equals("auto", StringComparison.OrdinalIgnoreCase))
        {
            var culture = CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            return Languages.Any(l => l.Code.Equals(culture, StringComparison.OrdinalIgnoreCase)) ? culture : "en";
        }

        var normalised = code.Split('-')[0].ToLowerInvariant();
        return Languages.Any(l => l.Code == normalised) ? normalised : "en";
    }

    public void SetLanguage(string code)
    {
        var resolved = ResolveLanguage(code);
        if (resolved == Language && _current.Count > 0)
        {
            return;
        }

        _current = LoadLanguage(resolved);
        Language = resolved;
        LanguageChanged?.Invoke(this, resolved);

        // Notify bindings (e.g. XAML menu items) that every translation changed.
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs("Item[]"));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Language)));
    }

    private Dictionary<string, string> LoadLanguage(string code) => _cache.GetOrAdd(code, key =>
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var assembly = typeof(JsonLocalizer).Assembly;
        var resourceName = assembly.GetManifestResourceNames()
            .FirstOrDefault(name => name.EndsWith($"Resources.{key}.json", StringComparison.OrdinalIgnoreCase));

        if (resourceName is not null)
        {
            using var stream = assembly.GetManifestResourceStream(resourceName);
            if (stream is not null)
            {
                Merge(result, stream);
            }
        }

        if (!string.IsNullOrEmpty(_overrideDirectory))
        {
            var path = Path.Combine(_overrideDirectory, $"{key}.json");
            if (File.Exists(path))
            {
                try
                {
                    using var stream = File.OpenRead(path);
                    Merge(result, stream);
                }
                catch (Exception)
                {
                    // Broken user translations must not break the UI.
                }
            }
        }

        return result;
    });

    private static void Merge(Dictionary<string, string> target, Stream stream)
    {
        using var document = JsonDocument.Parse(stream, new JsonDocumentOptions
        {
            AllowTrailingCommas = true,
            CommentHandling = JsonCommentHandling.Skip,
        });

        Flatten(document.RootElement, string.Empty, target);
    }

    private static void Flatten(JsonElement element, string prefix, Dictionary<string, string> target)
    {
        switch (element.ValueKind)
        {
            case JsonValueKind.Object:
                foreach (var property in element.EnumerateObject())
                {
                    var key = prefix.Length == 0 ? property.Name : $"{prefix}.{property.Name}";
                    Flatten(property.Value, key, target);
                }

                break;

            case JsonValueKind.Array:
                var index = 0;
                foreach (var item in element.EnumerateArray())
                {
                    Flatten(item, $"{prefix}.{index++}", target);
                }

                break;

            case JsonValueKind.String:
                target[prefix] = element.GetString() ?? string.Empty;
                break;

            case JsonValueKind.Number:
            case JsonValueKind.True:
            case JsonValueKind.False:
                target[prefix] = element.ToString();
                break;
        }
    }

    public bool TryGet(string key, out string value)
    {
        if (_current.TryGetValue(key, out var found) || _fallback.TryGetValue(key, out found))
        {
            value = found;
            return true;
        }

        value = key;
        return false;
    }

    public string Get(string key) => TryGet(key, out var value) ? value : key;

    public string Format(string key, params object?[] arguments)
    {
        var template = Get(key);
        if (arguments.Length == 0)
        {
            return template;
        }

        try
        {
            return string.Format(CultureInfo.CurrentCulture, template, arguments);
        }
        catch (FormatException)
        {
            return template;
        }
    }

    public string Format(string key, IReadOnlyDictionary<string, object?> values)
    {
        var template = Get(key);
        foreach (var (name, value) in values)
        {
            template = template.Replace($"{{{name}}}", value?.ToString() ?? string.Empty, StringComparison.Ordinal);
        }

        return template;
    }

    public string Plural(string key, int count, params object?[] arguments)
    {
        var suffix = count == 1 ? ".one" : ".other";
        var template = TryGet(key + suffix, out var found) ? found : Get(key);
        var allArguments = new object?[arguments.Length + 1];
        allArguments[0] = count;
        Array.Copy(arguments, 0, allArguments, 1, arguments.Length);

        try
        {
            return string.Format(CultureInfo.CurrentCulture, template, allArguments);
        }
        catch (FormatException)
        {
            return template;
        }
    }

    /// <summary>All keys of the currently active language, useful for tooling and tests.</summary>
    public IReadOnlyCollection<string> Keys => _current.Keys;

    /// <summary>Keys that exist in English but are missing in the given language.</summary>
    public IReadOnlyList<string> FindMissingKeys(string code)
    {
        var language = LoadLanguage(code);
        return [.. _fallback.Keys.Where(key => !language.ContainsKey(key)).OrderBy(static k => k, StringComparer.Ordinal)];
    }
}
