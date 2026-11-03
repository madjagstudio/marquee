using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Marquee.Host.Tests.TestSupport;
using Marquee.Providers.Hardware;

namespace Marquee.Host.Tests;

public class GpuDriverHistoryTests
{
    [Fact]
    public void Baseline_reordering_change_and_restart_match_by_identity()
    {
        using var temp = new TempDir();
        var path = temp.File("gpu-driver-versions.json");
        var log = new ListLog();
        var adapters = new List<GpuDriverVersion> { new("a", "Same GPU", "1"), new("b", "Same GPU", "9") };
        var history = new GpuDriverHistory(path, () => adapters, log);
        Assert.Empty(history.Check());
        Assert.True(log.Entries.Count == 0, string.Join(Environment.NewLine, log.Entries));
        adapters.Reverse();
        Assert.Empty(history.Check());
        adapters[1] = adapters[1] with { Version = "2" };
        Assert.Equal(new GpuDriverChange("Same GPU", "1", "2"), Assert.Single(history.Check()));
        Assert.Empty(new GpuDriverHistory(path, () => adapters, log).Check());
        Assert.Equal(["info: GPU driver changed for Same GPU: 1 -> 2."], log.Entries);
    }

    [Fact]
    public void Both_changes_are_returned_in_identity_order_with_case_and_whitespace_normalized()
    {
        using var temp = new TempDir();
        var path = temp.File("history.json");
        Check(path, [new("a", "Old name", "1"), new("b", "Old name", "9")]);

        var changes = Check(path, [new(" B ", "Integrated", " 10 "), new(" A ", "Discrete", "2")]);

        Assert.Equal([new GpuDriverChange("Discrete", "1", "2"), new GpuDriverChange("Integrated", "9", "10")], changes);
    }

    [Fact]
    public void Added_absent_unreadable_and_reappearing_adapters_keep_their_baselines()
    {
        using var temp = new TempDir();
        var path = temp.File("history.json");
        Check(path, [new("a", "A", "1"), new("b", "B", "9")]);
        Assert.Empty(Check(path, [new("c", "C", "3"), new("a", "A", " ")]));
        Assert.Empty(Check(path, [new("a", "A", "1"), new("c", "C", "3")]));
        Assert.Equal(new GpuDriverChange("B", "9", "10"), Assert.Single(Check(path, [new("b", "B", "10")])));
        Assert.Equal(3, ReadMap(path).Count);
    }

    [Fact]
    public void Conflicting_rows_do_not_change_history_and_duplicates_report_once()
    {
        using var temp = new TempDir();
        var path = temp.File("history.json");
        Check(path, [new("a", "A", "1")]);
        var before = File.ReadAllText(path);
        Assert.Empty(Check(path, [new("a", "A", "2"), new("A", "A", "3")]));
        Assert.Equal(before, File.ReadAllText(path));
        Assert.Single(Check(path, [new("a", "A", "2"), new("A", "A", "2")]));
    }

    [Fact]
    public void Serialization_contains_only_SHA256_associations_and_trimmed_versions()
    {
        using var temp = new TempDir();
        var path = temp.File("nested/history.json");
        Check(path, [new(@" PCI\PRIVATE-DEVICE ", "Private model name", " 32.0.23034.4 ")]);

        var map = ReadMap(path);
        Assert.Equal("32.0.23034.4", Assert.Single(map).Value);
        Assert.Equal(Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(@"PCI\PRIVATE-DEVICE"))), Assert.Single(map).Key);
        var json = File.ReadAllText(path);
        Assert.DoesNotContain("PRIVATE", json);
        Assert.DoesNotContain("Private model", json);
        Assert.DoesNotContain("timestamp", json);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Empty_or_failed_enumeration_never_replaces_history(bool throws)
    {
        using var temp = new TempDir();
        var path = temp.File("history.json");
        Check(path, [new("a", "A", "1")]);
        var before = File.ReadAllText(path);
        var log = new ListLog();
        var history = new GpuDriverHistory(path, () => throws ? throw new UnauthorizedAccessException("denied") : [], log);
        Assert.Empty(history.Check());
        Assert.Equal(before, File.ReadAllText(path));
        if (throws) Assert.Contains("denied", Assert.Single(log.Entries));
        var missing = temp.File("missing.json");
        Assert.Empty(new GpuDriverHistory(missing, () => [], log).Check());
        Assert.False(File.Exists(missing));
    }

    [Theory]
    [InlineData("")]
    [InlineData("broken")]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("{\"raw-device\":\"1\"}")]
    [InlineData("{\"KEY\":null}")]
    [InlineData("{\"KEY\":3}")]
    [InlineData("{\"KEY\":\" \"}")]
    [InlineData("{\"KEY\":\" 1 \"}")]
    [InlineData("{\"KEY\":{}}")]
    [InlineData("{\"KEY\":\"1\",\"KEY\":\"2\"}")]
    [InlineData("{\"KEY\":\"1\",\"invalid\":\"9\"}")]
    [InlineData("{\"GGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGGG\":\"1\"}")]
    public void Invalid_history_is_diagnosed_once_and_replaced_with_a_baseline(string json)
    {
        using var temp = new TempDir();
        var path = temp.Write("history.json", json.Replace("KEY", Key("a"), StringComparison.Ordinal));
        var log = new ListLog();
        Assert.Empty(Check(path, [new("a", "A", "2")], log));
        Assert.Contains("unusable", Assert.Single(log.Entries));
        Assert.Equal("2", Assert.Single(ReadMap(path)).Value);
    }

    [Fact]
    public void Oversized_history_is_rejected_before_parsing_even_if_valid_JSON()
    {
        using var temp = new TempDir();
        var path = temp.Write("history.json", new string(' ', 65536) + "{}");
        var log = new ListLog();
        Assert.Empty(Check(path, [new("a", "A", "2")], log));
        Assert.Contains("unusable", Assert.Single(log.Entries));
        Assert.Single(ReadMap(path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Failed_atomic_update_keeps_old_file_but_returns_detected_change(bool readOnly)
    {
        using var temp = new TempDir();
        var path = temp.File("history.json");
        Check(path, [new("a", "A", "1")]);
        var before = File.ReadAllText(path);
        var log = new ListLog();
        if (readOnly) File.SetAttributes(path, FileAttributes.ReadOnly);
        try
        {
            using var held = readOnly ? null : new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read);
            Assert.Single(Check(path, [new("a", "A", "2")], log));
        }
        finally { if (readOnly) File.SetAttributes(path, FileAttributes.Normal); }
        Assert.Equal(before, File.ReadAllText(path));
        Assert.Contains(log.Entries, entry => entry.Contains("can't save", StringComparison.Ordinal));
        Assert.Equal([path], Directory.GetFiles(temp.Path));
        Assert.Single(Check(path, [new("a", "A", "2")]));
    }

    [Fact]
    public void Denied_read_keeps_history_and_does_not_invent_a_change()
    {
        using var temp = new TempDir();
        var path = temp.File("history.json");
        Check(path, [new("a", "A", "1")]);
        var before = File.ReadAllText(path);
        var log = new ListLog();
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            Assert.Empty(Check(path, [new("a", "A", "2")], log));
        Assert.Contains("can't read", Assert.Single(log.Entries));
        Assert.Equal(before, File.ReadAllText(path));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Reparse_folder_or_destination_is_rejected_without_writing_through_it(bool destination)
    {
        using var temp = new TempDir();
        var target = temp.Folder("elsewhere");
        var original = temp.Write("elsewhere/history.json", "private contents");
        var link = temp.File("link");
        var start = new ProcessStartInfo("cmd.exe")
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardInput = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var arg in new[] { "/c", "mklink", "/J", link, target }) start.ArgumentList.Add(arg);
        using var process = Process.Start(start)!;
        process.StandardInput.Close();
        _ = process.StandardOutput.ReadToEndAsync();
        _ = process.StandardError.ReadToEndAsync();
        if (!process.WaitForExit(TimeSpan.FromSeconds(30)))
        {
            process.Kill(entireProcessTree: true);
            Assert.Fail("Junction creation timed out.");
        }
        Assert.Equal(0, process.ExitCode);
        try
        {
            var log = new ListLog();
            Assert.Empty(Check(destination ? link : Path.Combine(link, "history.json"), [new("a", "A", "1")], log));
            Assert.Contains("can't read", Assert.Single(log.Entries));
            Assert.Contains("reparse point", Assert.Single(log.Entries));
            Assert.Equal("private contents", File.ReadAllText(original));
            Assert.Equal(Path.GetFullPath(original), Assert.Single(Directory.GetFiles(target)));
        }
        finally { Directory.Delete(link); }
    }

    static IReadOnlyList<GpuDriverChange> Check(string path, IReadOnlyList<GpuDriverVersion> adapters, ListLog? log = null) =>
        new GpuDriverHistory(path, () => adapters, log ?? new ListLog()).Check();

    static Dictionary<string, string> ReadMap(string path) => JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path))!;
    static string Key(string id) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(id.ToUpperInvariant())));
}
