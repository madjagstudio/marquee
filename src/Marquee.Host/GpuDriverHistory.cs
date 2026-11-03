using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Marquee.Core.Files;
using Marquee.Core.Logging;
using Marquee.Host.Resources;
using Marquee.Providers.Hardware;

namespace Marquee.Host;

public sealed record GpuDriverChange(string AdapterName, string PreviousVersion, string CurrentVersion);

/// Diagnostic history only. Names and device IDs remain in memory; the file contains hashed associations and versions.
internal sealed class GpuDriverHistory(string path, Func<IReadOnlyList<GpuDriverVersion>> read, ILog log)
{
    const int MaxHistoryBytes = 64 * 1024;

    public IReadOnlyList<GpuDriverChange> Check()
    {
        GpuDriverVersion[] adapters;
        try
        {
            // Also validate injected observations: a conflicting version is unknown, not a guessed change.
            adapters = read()
                .Where(adapter => !string.IsNullOrWhiteSpace(adapter.AdapterId) && !string.IsNullOrWhiteSpace(adapter.Version))
                .Select(adapter => adapter with { AdapterId = adapter.AdapterId.Trim().ToUpperInvariant(), Version = adapter.Version.Trim() })
                .GroupBy(adapter => adapter.AdapterId, StringComparer.Ordinal)
                .Where(group => group.Select(adapter => adapter.Version).Distinct(StringComparer.Ordinal).Take(2).Count() == 1)
                .Select(group => group.First())
                .OrderBy(adapter => adapter.AdapterId, StringComparer.Ordinal)
                .ToArray();
        }
        catch (Exception ex)
        {
            log.Warn(Strings.GpuDriverReadFailed(ex.Message));
            return [];
        }

        if (adapters.Length == 0) return [];
        var changes = new List<GpuDriverChange>();
        var readCompleted = false;
        try
        {
            // Edit guards the read as well as the atomic replacement, holding the folder throughout. A read failure
            // never reaches this callback, so it cannot overwrite history we were unable to inspect.
            SafeFile.Edit(path, text =>
            {
                readCompleted = true;
                var saved = new SortedDictionary<string, string>(StringComparer.Ordinal);
                if (!(text.Length == 0 && !File.Exists(path)) && !TryParse(text, out saved))
                    log.Warn(Strings.GpuDriverHistoryInvalid(path));

                var updated = false;
                foreach (var adapter in adapters)
                {
                    var key = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(adapter.AdapterId)));
                    if (saved.TryGetValue(key, out var previous))
                    {
                        if (previous == adapter.Version) continue;
                        changes.Add(new GpuDriverChange(adapter.Name, previous, adapter.Version));
                        log.Info(Strings.GpuDriverChanged(adapter.Name, previous, adapter.Version));
                    }
                    saved[key] = adapter.Version;
                    updated = true;
                }
                // Absent adapters remain in saved. Avoid a write (and needless permission failures) when unchanged.
                return updated ? JsonSerializer.Serialize(saved) + "\n" : text;
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Warn(readCompleted
                ? Strings.GpuDriverHistorySaveFailed(path, ex.Message)
                : Strings.GpuDriverHistoryReadFailed(path, ex.Message));
        }

        // If saving failed, these are still useful this start. A later start may report the same change again.
        return changes;
    }

    static bool TryParse(string text, out SortedDictionary<string, string> saved)
    {
        saved = new(StringComparer.Ordinal);
        // SafeFile supplies guarded text; enforce the size ceiling before passing any input to the JSON parser.
        if (Encoding.UTF8.GetByteCount(text) > MaxHistoryBytes) return false;
        try
        {
            using var document = JsonDocument.Parse(text);
            if (document.RootElement.ValueKind != JsonValueKind.Object) return false;
            var parsed = new SortedDictionary<string, string>(StringComparer.Ordinal);
            foreach (var property in document.RootElement.EnumerateObject())
            {
                if (property.Name.Length != 64 || !property.Name.All(char.IsAsciiHexDigit)
                    || property.Value.ValueKind != JsonValueKind.String) return false;
                var version = property.Value.GetString()!;
                if (string.IsNullOrWhiteSpace(version) || version != version.Trim()
                    || !parsed.TryAdd(property.Name.ToUpperInvariant(), version)) return false;
            }
            saved = parsed;
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }
}
