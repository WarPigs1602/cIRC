using System.Text.RegularExpressions;
using CIrc.Core.Configuration;

namespace CIrc.Core.Client;

/// <summary>
/// Matches hostmasks with <c>*</c> and <c>?</c> wildcards and evaluates the configured ignore list.
/// </summary>
public sealed class IgnoreList
{
    private readonly Dictionary<string, Regex> _cache = new(StringComparer.OrdinalIgnoreCase);

    public List<IgnoreRule> Rules { get; set; } = [];

    public static Regex MaskToRegex(string mask)
    {
        var pattern = "^" + Regex.Escape(mask)
            .Replace("\\*", ".*", StringComparison.Ordinal)
            .Replace("\\?", ".", StringComparison.Ordinal) + "$";
        return new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    public bool Matches(string mask, string hostmask)
    {
        if (!_cache.TryGetValue(mask, out var regex))
        {
            regex = MaskToRegex(mask);
            _cache[mask] = regex;
        }

        return regex.IsMatch(hostmask);
    }

    /// <summary>True when the given hostmask should be ignored for the given kind of event.</summary>
    public bool IsIgnored(string hostmask, IgnoreFlags flags, string? network = null)
    {
        foreach (var rule in Rules)
        {
            if (string.IsNullOrWhiteSpace(rule.Mask))
            {
                continue;
            }

            if (rule.Network is not null && network is not null &&
                !rule.Network.Equals(network, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            if ((rule.Flags & flags) == 0)
            {
                continue;
            }

            if (Matches(rule.Mask, hostmask))
            {
                return true;
            }
        }

        return false;
    }

    public void Add(string mask, IgnoreFlags flags = IgnoreFlags.All, string? network = null)
    {
        if (Rules.Any(r => r.Mask.Equals(mask, StringComparison.OrdinalIgnoreCase)))
        {
            return;
        }

        Rules.Add(new IgnoreRule { Mask = mask, Flags = flags, Network = network });
    }

    public bool Remove(string mask) => Rules.RemoveAll(r => r.Mask.Equals(mask, StringComparison.OrdinalIgnoreCase)) > 0;
}
