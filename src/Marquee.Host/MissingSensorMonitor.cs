using Marquee.Core.Logging;
using Marquee.Core.Sensors;
using Marquee.Host.Resources;

namespace Marquee.Host;

/// Tracks continuous absence of the current theme's keys. The caller supplies snapshots and schedules evaluation.
internal sealed class MissingSensorMonitor(ILog log, TimeProvider time, Func<string, string?>? context = null)
{
    public static readonly TimeSpan Grace = TimeSpan.FromSeconds(30);

    readonly object _gate = new();
    readonly Dictionary<string, Entry> _entries = new(StringComparer.Ordinal);
    ProblemSnapshot _snapshot = new(Array.AsReadOnly(Array.Empty<string>()), Array.AsReadOnly(Array.Empty<string>()));

    public void Configure(IReadOnlyDictionary<string, string> required)
    {
        lock (_gate)
        {
            // Copy with our comparer: the caller's dictionary may use different comparison rules.
            var next = new Dictionary<string, string>(required, StringComparer.Ordinal);
            foreach (var key in _entries.Keys.Where(key => !next.ContainsKey(key)).ToArray())
                _entries.Remove(key);
            foreach (var (key, source) in next)
            {
                if (!_entries.TryGetValue(key, out var entry) || entry.Source != source)
                    _entries[key] = new Entry(source, time.GetTimestamp());
            }
            PublishProblems();
        }
    }

    public void Evaluate(SensorSnapshot snapshot)
    {
        foreach (var message in EvaluateWarnings(snapshot)) log.Warn(message);
    }

    // EngineRun also serializes configuration and teardown. Let it release that gate before logging too.
    public IReadOnlyList<string> EvaluateWarnings(SensorSnapshot snapshot)
    {
        var warnings = new List<string>();
        lock (_gate)
        {
            var timestamp = time.GetTimestamp();
            foreach (var (key, entry) in _entries)
            {
                var written = snapshot.TryGetWriteTimes(key, out var updatedAt, out var expiresAt);
                // An expired entry can still prove recovery between evaluations. Zero/negative TTLs never had
                // a fresh value. Anchor elapsed absence to expiry once, then keep timing it monotonically.
                // Equal write/expiry times describe the same availability interval, so counting them as one
                // recovery is harmless. A different expiry at the same tick must still reset absence timing.
                if (written && (entry.LastUpdatedAt != updatedAt || entry.LastExpiresAt != expiresAt)
                    && !(expiresAt <= updatedAt))
                {
                    entry.LastUpdatedAt = updatedAt;
                    entry.LastExpiresAt = expiresAt;
                    entry.Warning = null;
                    entry.MissingSince = MissingSinceExpiry();
                }
                if (snapshot.TryGet(key, out _))
                {
                    entry.MissingSince = null;
                    entry.Warning = null;
                }
                else
                {
                    entry.MissingSince ??= MissingSinceExpiry();
                    if (entry.Warning is null && time.GetElapsedTime(entry.MissingSince.Value) >= Grace)
                    {
                        entry.Warning = Strings.MissingSensor(key, entry.Source, Grace.TotalSeconds);
                        if (context?.Invoke(key) is { Length: > 0 } suffix) entry.Warning += " " + suffix;
                        warnings.Add(entry.Warning);
                    }
                }

                long MissingSinceExpiry()
                {
                    var age = expiresAt is { } expiry && expiry < snapshot.Now ? snapshot.Now - expiry : TimeSpan.Zero;
                    // An old stored reading must not consume the grace of a newly configured key/source.
                    var elapsed = time.GetElapsedTime(entry.ConfiguredAt, timestamp);
                    if (age > elapsed) age = elapsed;
                    return timestamp - (long)(age.TotalSeconds * time.TimestampFrequency);
                }
            }
            PublishProblems();
        }
        return warnings;
    }

    // Capture once when consuming both lists; separate property reads can span two evaluations.
    public ProblemSnapshot Snapshot => Volatile.Read(ref _snapshot);

    public IReadOnlyList<string> Problems => Snapshot.Problems;
    public IReadOnlyList<string> ProblemKeys => Snapshot.ProblemKeys;

    internal sealed record ProblemSnapshot(IReadOnlyList<string> Problems, IReadOnlyList<string> ProblemKeys);

    public void Clear()
    {
        lock (_gate)
        {
            _entries.Clear();
            PublishProblems();
        }
    }

    // Called only under _gate. Old snapshots stay unchanged and cannot be mutated through a cast.
    void PublishProblems()
    {
        var missing = _entries.Where(pair => pair.Value.Warning is not null)
            .OrderBy(pair => pair.Key, StringComparer.Ordinal).ToArray();
        Volatile.Write(ref _snapshot, new ProblemSnapshot(
            Array.AsReadOnly(missing.Select(pair => pair.Value.Warning!).ToArray()),
            Array.AsReadOnly(missing.Select(pair => pair.Key).ToArray())));
    }

    sealed class Entry(string source, long missingSince)
    {
        public string Source { get; } = source;
        public long ConfiguredAt { get; } = missingSince;
        public DateTimeOffset? LastUpdatedAt { get; set; }
        public DateTimeOffset? LastExpiresAt { get; set; }
        public long? MissingSince { get; set; } = missingSince;
        public string? Warning { get; set; }
    }
}
