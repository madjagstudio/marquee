using Marquee.Core.Sensors;
using Marquee.Host.Resources;

namespace Marquee.Host;

/// Expected inputs for a key, even before its first reading. The store does not track which writer supplied a value.
internal static class SensorKeySources
{
    /// PresentMon writes only while the foreground app presents frames. Absence on the desktop is normal.
    public static bool ExpectedWhenIdle(string key) => key is not ("fps" or "frametime") && !Family(key, "fps.");

    public static string Describe(string key, EngineSettings settings)
    {
        // HardwareKeyMap emits these four families (including voltage under cpu/gpu and each named fan).
        if (Family(key, "cpu.") || Family(key, "gpu.") || Family(key, "ram.") || Family(key, "fan."))
            return settings.Sensors switch
            {
                SensorSourceNames.LibreHardwareMonitor => Strings.SensorSourceLhmFallback,
                SensorSourceNames.HwInfo => Strings.SensorSourceHwInfo,
                SensorSourceNames.None => Strings.SensorSourceHardwareDisabled,
                _ => Strings.SensorSourceUnknown,
            };

        if (!ExpectedWhenIdle(key))
            return settings.GameFps ? Strings.SensorSourcePresentMon : Strings.SensorSourcePresentMonDisabled;
        if (Family(key, "claude.sessions."))
            return settings.ClaudeSessions ? Strings.SensorSourceClaudeSessions : Strings.SensorSourceClaudeSessionsDisabled;

        // Only /usage supplies model limits; both inputs supply the common windows and updated_at.
        if (key is "claude.seven_day_model.pct" or "claude.seven_day_model.resets_at" or "claude.seven_day_model.name")
            return settings.ClaudeUsage ? Strings.SensorSourceClaudeUsage : Strings.SensorSourceClaudeUsageDisabled;
        if (key is "claude.five_hour.pct" or "claude.five_hour.resets_at"
            or "claude.seven_day.pct" or "claude.seven_day.resets_at" or "claude.updated_at")
            return settings.ClaudeUsage ? Strings.SensorSourceClaudeShared : Strings.SensorSourceClaudeBridgeUsageDisabled;
        if (Family(key, "claude."))
            return Strings.SensorSourceClaudeBridge;
        if (Family(key, "codex."))
            return settings.Codex ? Strings.SensorSourceCodex : Strings.SensorSourceCodexDisabled;
        if (Family(key, "custom."))
            return settings.HttpPort is null ? Strings.SensorSourceCustomDisabled : Strings.SensorSourceCustom;
        return Strings.SensorSourceUnknown;
    }

    public static string? Context(string key, EngineSettings settings, IReadOnlyList<GpuDriverChange> changes)
    {
        if (!(Family(key, "cpu.") || Family(key, "gpu.") || Family(key, "ram.") || Family(key, "fan."))) return null;
        var guidance = settings.Sensors switch
        {
            SensorSourceNames.LibreHardwareMonitor => Strings.MissingHardwareFallback,
            SensorSourceNames.HwInfo => Strings.MissingHardwareHwInfo,
            _ => null,
        };
        if (guidance is null) return null;
        if (!Family(key, "gpu.") || changes.Count == 0) return guidance;

        // Canonical keys have no reliable Windows adapter identity; list all startup changes without attributing one.
        var descriptions = changes.Select(change => Strings.GpuDriverChangeDetail(
            change.AdapterName, change.PreviousVersion, change.CurrentVersion));
        return guidance + " " + Strings.MissingGpuDriverChange(string.Join("; ", descriptions));
    }

    static bool Family(string key, string prefix) => key.StartsWith(prefix, StringComparison.Ordinal);
}
