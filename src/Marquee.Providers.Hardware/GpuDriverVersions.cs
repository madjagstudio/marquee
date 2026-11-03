using System.Management;

namespace Marquee.Providers.Hardware;

public sealed record GpuDriverVersion(string AdapterId, string Name, string Version);

public static class GpuDriverVersions
{
    const string Query = "SELECT PNPDeviceID, Name, DriverVersion FROM Win32_VideoController";

    /// Windows adapter identities and Windows driver versions, not vendor package versions. Failures propagate to
    /// the diagnostic history boundary; an unavailable WMI service must not look like a successful observation.
    public static IReadOnlyList<GpuDriverVersion> Read()
    {
        using var searcher = new ManagementObjectSearcher("root\\CIMV2", Query, new System.Management.EnumerationOptions
        {
            Timeout = TimeSpan.FromSeconds(5),
            ReturnImmediately = true,
            Rewindable = false,
        });
        using var results = searcher.Get();
        var rows = new List<Row>();
        foreach (ManagementBaseObject result in results)
        {
            using (result)
                rows.Add(new Row(result["PNPDeviceID"] as string, result["Name"] as string, result["DriverVersion"] as string));
        }
        return Normalize(rows);
    }

    internal sealed record Row(string? AdapterId, string? Name, string? Version);

    /// Materialize only ordinary records. One contradictory adapter must not hide valid observations of the others.
    internal static IReadOnlyList<GpuDriverVersion> Normalize(IEnumerable<Row> rows) => rows
        .Where(row => !string.IsNullOrWhiteSpace(row.AdapterId) && !string.IsNullOrWhiteSpace(row.Version))
        .Select(row => new GpuDriverVersion(row.AdapterId!.Trim(), row.Name?.Trim() ?? "", row.Version!.Trim()))
        .GroupBy(adapter => adapter.AdapterId, StringComparer.OrdinalIgnoreCase)
        .Where(group => group.Select(adapter => adapter.Version).Distinct(StringComparer.Ordinal).Take(2).Count() == 1)
        .Select(group => group.First())
        .OrderBy(adapter => adapter.AdapterId, StringComparer.OrdinalIgnoreCase)
        .ToArray();
}
