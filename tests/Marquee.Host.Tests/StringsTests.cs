using System.Globalization;
using Marquee.Core.Sensors;
using Marquee.Host.Resources;
using Marquee.Host.Tests.TestSupport;
using Marquee.Providers.Hardware;

namespace Marquee.Host.Tests;

/// These tests swap Strings.ResourceManager and the culture, so they run in a collection of their own, after every
/// other test has finished and one at a time (SwappedResourcesCollection).
[Collection(nameof(SwappedResources))]
public class StringsTests
{
    [Fact]
    public void Messages_come_from_the_compiled_English_resources()
    {
        Assert.Equal("Codex limits", Strings.CodexLimitsSource);
        Assert.Equal("Showing theme 'neon'.", Strings.ShowingTheme("neon"));
        Assert.Equal("No reading for 'gpu.temp' from lhm (LibreHardwareMonitor) for 30 seconds; the current theme uses this key.",
            Strings.MissingSensor("gpu.temp", "lhm (LibreHardwareMonitor)", MissingSensorMonitor.Grace.TotalSeconds));
    }

    [Fact]
    public void Missing_reading_duration_is_formatted_from_the_argument()
    {
        Assert.Equal("No reading for 'gpu.temp' from lhm for 12.5 seconds; the current theme uses this key.",
            Strings.MissingSensor("gpu.temp", "lhm", 12.5));
    }

    [Fact]
    public void Missing_driver_context_and_check_failures_use_translated_resources()
    {
        using var resources = SwappedResources.Pseudo();
        var settings = new EngineSettings { ThemeFolder = "theme" };
        GpuDriverChange[] changes = [new("GPU", "1", "2")];
        Assert.Equal("[!For automatic fallback, start HWiNFO with Settings > Shared Memory Support enabled.!] " +
            "[!Windows reported a GPU driver change at startup ([!GPU: 1 -> 2!]); it may be the cause.!]",
            SensorKeySources.Context("gpu.temp", settings, changes));
        Assert.Equal("[!Start HWiNFO with Settings > Shared Memory Support enabled.!]",
            SensorKeySources.Context("gpu.temp", settings with { Sensors = "hwinfo" }, []));
        Assert.Equal("[!Could not check GPU driver changes: denied!]", Strings.GpuDriverCheckFailed("denied"));
    }

    [Fact]
    public void Driver_changes_and_diagnostics_use_translated_resources()
    {
        using var temp = new TempDir();
        using var resources = SwappedResources.Pseudo();
        var path = temp.File("drivers.json");
        var log = new ListLog();
        IReadOnlyList<GpuDriverVersion> adapters = [new("a", "GPU", "1")];
        var history = new GpuDriverHistory(path, () => adapters, log);
        history.Check();
        adapters = [new("a", "GPU", "2")];
        using (new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read)) history.Check();
        using (new FileStream(path, FileMode.Open, FileAccess.ReadWrite, FileShare.None)) history.Check();
        File.WriteAllText(path, "invalid");
        history.Check();
        new GpuDriverHistory(path, () => throw new InvalidOperationException("WMI unavailable"), log).Check();

        Assert.Equal(5, log.Entries.Count);
        Assert.Contains("info: [!GPU driver changed for GPU: 1 -> 2.!]", log.Entries);
        Assert.All(log.Entries, entry =>
        {
            Assert.Contains(": [!", entry);
            Assert.EndsWith("!]", entry);
        });
    }

    [Fact]
    public void The_resources_and_the_Strings_members_match_both_ways()
    {
        var keys = StringResources.English(Strings.ResourceManager).Keys.Order(StringComparer.Ordinal);
        var members = StringResources.MessageNames(typeof(Strings)).Order(StringComparer.Ordinal);

        Assert.Equal(keys, members);
    }

    [Fact]
    public void Every_message_has_text()
    {
        foreach (var (key, text) in StringResources.English(Strings.ResourceManager))
            Assert.False(string.IsNullOrWhiteSpace(text), $"{key} is empty.");
    }

    [Fact]
    public void Plain_messages_have_no_placeholders()
    {
        foreach (var property in StringResources.Properties(typeof(Strings)))
            Assert.True(StringResources.PlaceholderCount((string)property.GetValue(null)!) == 0, $"{property.Name} has a placeholder; make it a method.");
    }

    [Fact]
    public void Each_method_takes_one_argument_per_placeholder()
    {
        var english = StringResources.English(Strings.ResourceManager);
        foreach (var method in StringResources.Methods(typeof(Strings)))
        {
            Assert.Equal(method.GetParameters().Length, StringResources.PlaceholderCount(english[method.Name]));
            // string.Format throws on a placeholder with no argument, so this catches a {2} among two parameters.
            Assert.IsType<string>(method.Invoke(null, StringResources.DummyArguments(method)));
        }
    }

    [Fact]
    public void Lookups_ask_for_the_users_UI_language()
    {
        using var culture = new CultureScope("de-DE");
        using var resources = SwappedResources.Pseudo();

        _ = Strings.NoScreenFound;

        Assert.Equal(CultureInfo.GetCultureInfo("de-DE"), Assert.Single(resources.Cultures));
    }

    [Fact]
    public void A_missing_message_is_a_bug_that_names_the_key()
    {
        using var resources = SwappedResources.Empty();

        var error = Assert.Throws<InvalidOperationException>(() => Strings.NoScreenFound);

        Assert.Contains(nameof(Strings.NoScreenFound), error.Message);
    }

    [Fact]
    public void A_translation_reaches_the_log()
    {
        using var resources = SwappedResources.Pseudo();
        var log = new ListLog();

        AgentSources.Create([AgentSource.CodexLimits], log, (_, _) => throw new IOException("disk gone"));

        Assert.Equal(["error: [![!Codex limits!] is unavailable: disk gone!]"], log.Entries);
    }

    [Fact]
    public void Hardware_fallback_transitions_faults_and_raw_attribution_use_resources()
    {
        using var resources = SwappedResources.Pseudo();
        var primary = new FallbackHardwareProviderTests.FakeProvider();
        var fallback = new FallbackHardwareProviderTests.FakeProvider();
        fallback.Values["gpu.temp"] = 61;
        var log = new ListLog();
        using var composite = new FallbackHardwareProvider(primary, fallback, log);
        var store = new SensorStore();

        composite.Poll(store);
        fallback.Throw = true;
        composite.Poll(store); // A failure is reported once a key actually depends on fallback.
        fallback.Throw = false;
        primary.Values["gpu.temp"] = 48;
        composite.Poll(store);
        primary.Throw = fallback.Throw = true;
        Assert.Throws<InvalidOperationException>(() => composite.Poll(store));

        Assert.Equal("[!Hardware sensors (LibreHardwareMonitor with HWiNFO fallback; raw: LibreHardwareMonitor)!]", composite.Name);
        Assert.Equal(new[]
        {
            "info: [!Hardware key 'gpu.temp' is using HWiNFO because LibreHardwareMonitor has no fresh reading.!]",
            "error: [![!hwinfo (HWiNFO)!] is unavailable: sensor read failed; check driver access!]",
            "info: [!Hardware key 'gpu.temp' is using LibreHardwareMonitor again.!]",
            "error: [![!lhm (LibreHardwareMonitor)!] is unavailable: sensor read failed; check driver access!]",
        }, log.Entries);
    }

    [Fact]
    public void Missing_reading_warnings_and_source_descriptions_use_translated_resources()
    {
        using var resources = SwappedResources.Pseudo();
        var time = new ManualTime(DateTimeOffset.UnixEpoch);
        var log = new ListLog();
        var monitor = new MissingSensorMonitor(log, time);
        var settings = new EngineSettings { ThemeFolder = "theme" };
        monitor.Configure(new Dictionary<string, string> { ["gpu.temp"] = SensorKeySources.Describe("gpu.temp", settings) });
        time.Advance(TimeSpan.FromSeconds(30));
        monitor.Evaluate(new SensorStore(time.GetUtcNow).Snapshot());

        Assert.Equal("warn: [!No reading for 'gpu.temp' from [!lhm (LibreHardwareMonitor, with HWiNFO fallback)!] for 30 seconds; the current theme uses this key.!]",
            Assert.Single(log.Entries));
        foreach (var key in new[] { "gpu.temp", "fps", "claude.sessions.total", "claude.five_hour.pct",
                     "claude.seven_day_model.name", "claude.context.pct", "codex.primary.pct", "custom.build", "unknown" })
        {
            Assert.StartsWith("[!", SensorKeySources.Describe(key, settings));
            Assert.StartsWith("[!", SensorKeySources.Describe(key, settings with
            {
                Sensors = "none", GameFps = false, ClaudeSessions = false, ClaudeUsage = false, Codex = false, HttpPort = null,
            }));
        }
        Assert.StartsWith("[!", SensorKeySources.Describe("gpu.temp", settings with { Sensors = "hwinfo" }));
    }
}
