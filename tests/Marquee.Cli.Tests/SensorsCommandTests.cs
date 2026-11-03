using Marquee.Cli.Tests.TestSupport;
using Marquee.Core.Config;
using Marquee.Core.Logging;
using Marquee.Core.Sensors;
using Marquee.Host;
using Marquee.Providers.Hardware;

namespace Marquee.Cli.Tests;

/// `marquee sensors`: its flags, and the raw listing `--raw` adds. The command itself reads the hardware, so these test
/// its parts; the raw listing tests capture the console, so they run in its collection.
[Collection(nameof(ConsoleCapture))]
public class SensorsCommandTests
{
    [Fact]
    public void Every_flag_lands_in_the_options()
    {
        var options = SensorsCommand.Parse(["--sensors", "hwinfo", "--no-claude-usage", "--raw", "--primary-only", "--config", "my.yaml"]);

        Assert.Equal(new SensorsCommand.Options { Sensors = "hwinfo", ClaudeUsage = false, Raw = true, PrimaryOnly = true, ConfigFile = "my.yaml" }, options);
    }

    [Fact]
    public void Without_flags_everything_comes_from_config_yaml_and_raw_is_off()
    {
        Assert.Equal(new SensorsCommand.Options(), SensorsCommand.Parse([]));
        Assert.False(SensorsCommand.Parse([])!.Raw);
    }

    [Theory]
    [InlineData("--sensors", "aida64")]
    [InlineData("--sensors")]
    [InlineData("--config")]
    [InlineData("--raw", "yes")]
    [InlineData("--keys-only", "--raw")]
    [InlineData("--raw", "--keys-only")]
    [InlineData("--primary-only", "yes")]
    [InlineData("--keys-only", "yes")]
    [InlineData("--unknown")]
    public void A_bad_flag_means_usage(params string[] args)
    {
        Assert.Null(SensorsCommand.Parse(args));
    }

    [Fact]
    public void Usage_shows_the_command()
    {
        Assert.Contains("marquee sensors [--sensors lhm|hwinfo|none] [--no-claude-usage] [--raw | --keys-only] [--primary-only] [--config <file>]", Strings.Usage);
        Assert.Contains("--primary-only disables fallback for this listing", Strings.Usage);
        Assert.Contains("skips agents and sends diagnostics to stderr", Strings.Usage);
    }

    [Theory]
    [InlineData("lhm")]
    [InlineData("hwinfo")]
    [InlineData("none")]
    public void Diagnostic_flags_can_be_combined_for_every_source(string source)
    {
        Assert.Equal(new SensorsCommand.Options { Sensors = source, PrimaryOnly = true, KeysOnly = true },
            SensorsCommand.Parse(["--sensors", source, "--primary-only", "--keys-only"]));
    }

    [Fact]
    public void Hardware_keys_are_fresh_hardware_only_and_sorted_ordinally()
    {
        using var culture = new CultureScope("tr-TR");
        var now = DateTimeOffset.UtcNow;
        var store = new SensorStore(() => now);
        foreach (var key in new[] { "ram.used", "gpu.temp", "fan.rpm", "cpu.z", "cpu.a", "cpu.Z", "custom.cpu.temp", "claude.usage", "fps", "GPU.temp", "cpus.load" })
            store.Set(key, 1);
        store.Set("gpu.clock", 100, TimeSpan.FromSeconds(1));
        now += TimeSpan.FromSeconds(1);

        Assert.Equal(["cpu.Z", "cpu.a", "cpu.z", "fan.rpm", "gpu.temp", "ram.used"], SensorsCommand.HardwareKeys(store.Snapshot()));
    }

    sealed class PublishingSource(Action<SensorStore> publish) : ISensorProvider
    {
        public string Name => "fake";
        public TimeSpan Interval => TimeSpan.FromSeconds(1);
        public int Polls { get; private set; }
        public bool Disposed { get; private set; }
        public void Poll(SensorStore store) { Polls++; publish(store); }
        public void Dispose() => Disposed = true;
    }

    static IReadOnlyList<ISensorProvider> UnexpectedAgents(bool enabled, ILog log) =>
        throw new InvalidOperationException("Keys-only must not construct or poll agents.");

    [Theory]
    [InlineData(false, true)]
    [InlineData(true, true)]
    [InlineData(false, false)]
    public void Keys_only_prints_two_poll_hardware_results_and_routes_all_diagnostics_to_stderr(bool primaryOnly, bool claudeUsage)
    {
        using var console = new ConsoleCapture();
        var calls = new List<string>();
        var source = new PublishingSource(store =>
        {
            store.Set("gpu.temp", 42);
            store.Set("cpu.load", 10);
            store.Set("custom.value", 99);
            store.Set("gpu.clock", 100, TimeSpan.Zero);
        });
        ISensorProvider Build(string name, ILog log, string factory)
        {
            calls.Add(factory + ":" + name);
            log.Info("source info");
            log.Warn("source warning");
            log.Error("source error");
            return source;
        }

        var result = SensorsCommand.Run(new() { KeysOnly = true, PrimaryOnly = primaryOnly, ConfigFile = "chosen.yaml" },
            loadConfig: (path, log) =>
            {
                Assert.Equal("chosen.yaml", path);
                log.Info("config info");
                return new MarqueeConfig { Sensors = "lhm", ClaudeUsage = claudeUsage };
            },
            create: (name, log) => Build(name, log, "composite"),
            createPrimary: (name, log) => Build(name, log, "primary"),
            createAgents: UnexpectedAgents);

        Assert.Equal(0, result);
        Assert.Equal([primaryOnly ? "primary:lhm" : "composite:lhm"], calls);
        Assert.Equal(2, source.Polls);
        Assert.True(source.Disposed);
        Assert.Equal("cpu.load" + Environment.NewLine + "gpu.temp" + Environment.NewLine, console.Out);
        Assert.Contains("config info", console.Error);
        Assert.Contains("source info", console.Error);
        Assert.Contains(Strings.LogWarning("source warning"), console.Error);
        Assert.Contains(Strings.LogError("source error"), console.Error);
    }

    [Fact]
    public void Fallback_information_does_not_pollute_key_output()
    {
        using var console = new ConsoleCapture();
        var result = SensorsCommand.Run(new() { KeysOnly = true },
            loadConfig: (_, _) => new(),
            create: (_, log) => new FallbackHardwareProvider(
                new PublishingSource(store => store.Set("gpu.load", 10)),
                new PublishingSource(store => store.Set("gpu.temp", 42)), log),
            createAgents: UnexpectedAgents);

        Assert.Equal(0, result);
        Assert.Equal("gpu.load" + Environment.NewLine + "gpu.temp" + Environment.NewLine, console.Out);
        Assert.Contains("gpu.temp", console.Error);
        Assert.Contains("HWiNFO", console.Error);
    }

    [Theory]
    [InlineData("none")]
    [InlineData("expired")]
    [InlineData("nonhardware")]
    [InlineData("failed")]
    public void Keys_only_returns_failure_without_fresh_hardware(string scenario)
    {
        using var console = new ConsoleCapture();
        var result = SensorsCommand.Run(new() { KeysOnly = true },
            loadConfig: (_, _) => new(),
            create: (_, _) => scenario switch
            {
                "none" => null,
                "failed" => new FailingHardware(),
                "expired" => new PublishingSource(store => store.Set("gpu.temp", 42, TimeSpan.Zero)),
                _ => new PublishingSource(store => store.Set("agent.value", 1)),
            },
            createAgents: UnexpectedAgents);

        Assert.Equal(1, result);
        Assert.Empty(console.Out);
        Assert.Contains(scenario == "failed"
            ? Strings.SourceFailed("LibreHardwareMonitor", "LHM driver access denied; run elevated")
            : Strings.NoHardwareKeys, console.Error);
    }

    [Theory]
    [InlineData("hwinfo", true)]
    [InlineData("none", true)]
    [InlineData("lhm", false)]
    public void Ordinary_listing_keeps_agents_values_raw_rows_and_console_log_routing(string sourceName, bool primaryOnly)
    {
        using var console = new ConsoleCapture();
        var agentsCalled = false;
        ISensorProvider? Build(string name, ILog log)
        {
            Assert.Equal(sourceName, name); // Explicit option overrides config.
            log.Info("ordinary source info");
            return name == "none" ? null : new FakeSource(R(HardwareKind.Cpu, "CPU", "Voltage", "CPU Core", 1.25));
        }
        var result = SensorsCommand.Run(new() { Sensors = sourceName, PrimaryOnly = primaryOnly, Raw = true },
            loadConfig: (_, _) => new() { Sensors = "lhm" },
            create: (name, log) => { Assert.False(primaryOnly); return Build(name, log); },
            createPrimary: (name, log) => { Assert.True(primaryOnly); return Build(name, log); },
            createAgents: (enabled, _) =>
            {
                Assert.True(enabled);
                agentsCalled = true;
                return [new PublishingSource(store => store.Set("agent.value", 7))];
            });

        Assert.Equal(0, result);
        Assert.True(agentsCalled);
        Assert.Contains("ordinary source info", console.Out);
        Assert.DoesNotContain("ordinary source info", console.Error);
        Assert.Contains("agent.value                  7", console.Out);
        if (sourceName == "none") Assert.Contains(Strings.NoRawReadings, console.Error);
        else Assert.Contains("CPU Core", console.Out);
    }

    static RawReading R(HardwareKind hardware, string device, string type, string label, double value, string unit = "") =>
        new(hardware, device, type, label, value, unit);

    [Fact]
    public void Raw_lines_are_sorted_by_hardware_then_device_then_type_then_label()
    {
        var lines = SensorsCommand.RawLines(
        [
            R(HardwareKind.Other, "Nuvoton NCT6799D", "Voltage", "Vcore", 1.37),
            R(HardwareKind.Gpu, "AMD Radeon RX 7900 XTX", "Fan", "GPU Fan", 1450),
            R(HardwareKind.Cpu, "AMD Ryzen 7 5800X", "Voltage", "SoC (SVI2 TFN)", 1.1),
            R(HardwareKind.Cpu, "AMD Ryzen 7 5800X", "Voltage", "core (SVI2 TFN)", 1.356),
            R(HardwareKind.Cpu, "AMD Ryzen 7 5800X", "Temperature", "Core (Tctl/Tdie)", 68.25),
            R(HardwareKind.Gpu, "AMD Radeon RX 7900 XTX", "Voltage", "GPU Core", 1.05),
            R(HardwareKind.Gpu, "AMD Radeon(TM) Graphics", "Voltage", "GPU Core", 0.7),
            R(HardwareKind.Gpu, "AMD Radeon RX 7900 XTX", "Control", "GPU Fan", 35),
            R(HardwareKind.Memory, "Total Memory", "Data", "Memory Used", 16),
        ]);

        // A source's devices keep its order, which is the order the key map prefers them in.
        Assert.Equal(
            [
                "Cpu    Temperature Core (Tctl/Tdie)                 68.25          AMD Ryzen 7 5800X",
                "Cpu    Voltage     core (SVI2 TFN)                  1.356          AMD Ryzen 7 5800X",
                "Cpu    Voltage     SoC (SVI2 TFN)                   1.1            AMD Ryzen 7 5800X",
                "Gpu    Control     GPU Fan                          35             AMD Radeon RX 7900 XTX",
                "Gpu    Fan         GPU Fan                          1450           AMD Radeon RX 7900 XTX",
                "Gpu    Voltage     GPU Core                         1.05           AMD Radeon RX 7900 XTX",
                "Gpu    Voltage     GPU Core                         0.7            AMD Radeon(TM) Graphics",
                "Memory Data        Memory Used                      16             Total Memory",
                "Other  Voltage     Vcore                            1.37           Nuvoton NCT6799D",
            ],
            lines);
    }

    [Fact]
    public void Raw_values_carry_the_sources_unit_and_look_the_same_in_every_culture()
    {
        using var culture = new CultureScope("de-DE");

        var line = Assert.Single(SensorsCommand.RawLines([R(HardwareKind.Cpu, "CPU [#0]: Intel Core i7-12700K", "Voltage", "Vcore", 1.2345678, "V")]));

        Assert.Equal("Cpu    Voltage     Vcore                            1.2346 V       CPU [#0]: Intel Core i7-12700K", line);
    }

    /// A source that forgets everything once disposed, which IRawReadings allows.
    sealed class FakeSource(params RawReading[] readings) : ISensorProvider, IRawReadings
    {
        public bool Disposed { get; private set; }
        public string Name => Disposed ? "" : "Hardware sensors (fake)";
        public TimeSpan Interval => TimeSpan.FromSeconds(1);
        public IReadOnlyList<RawReading> LastReadings => Disposed ? [] : readings;
        public void Poll(SensorStore store) => store.Set("cpu.voltage", 1.25, TimeSpan.FromSeconds(5));
        public void Dispose() => Disposed = true;
    }

    sealed class RecordingLog : ILog
    {
        public List<string> Entries { get; } = [];
        public void Info(string message) => Entries.Add(message);
        public void Warn(string message) => Entries.Add(message);
        public void Error(string message) => Entries.Add(message);
    }

    sealed class FailingHardware : ISensorProvider
    {
        public string Name => "LibreHardwareMonitor";
        public TimeSpan Interval => TimeSpan.FromSeconds(1);
        public void Poll(SensorStore store) => throw new InvalidOperationException("LHM driver access denied; run elevated");
        public void Dispose() { }
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Hardware_failure_is_reported_unless_fallback_publishes_readings(bool fallbackWorks)
    {
        var log = new RecordingLog();
        var store = new SensorStore();
        store.Set("agent.value", 1); // Unrelated readings must not turn hardware failure into CLI success.
        var source = new FallbackHardwareProvider(new FailingHardware(),
            fallbackWorks ? new FakeSource() : new FailingHardware(), log);

        var listing = SensorsCommand.PollHardware(source, store, log, twice: false);

        if (fallbackWorks)
        {
            Assert.NotNull(listing);
            Assert.True(store.Snapshot().TryGet("cpu.voltage", out _));
        }
        else
        {
            Assert.Null(listing); // Run returns exit code 1 on this result, before listing agent keys.
            Assert.Contains(Strings.SourceFailed(source.Name, "LHM driver access denied; run elevated"), log.Entries);
        }
    }

    [Fact]
    public void The_sources_name_and_readings_are_taken_before_it_is_closed()
    {
        var source = new FakeSource(R(HardwareKind.Cpu, "CPU", "Voltage", "CPU Core", 1.25));
        var store = new SensorStore();

        var hardware = SensorsCommand.PollHardware(source, store, new RecordingLog(), twice: false);

        Assert.True(source.Disposed);
        Assert.Equal("Hardware sensors (fake)", hardware!.Source);
        Assert.Equal([R(HardwareKind.Cpu, "CPU", "Voltage", "CPU Core", 1.25)], hardware.Readings);
        Assert.True(store.Snapshot().TryGet("cpu.voltage", out _));
    }

    [Fact]
    public void Raw_prints_the_hardware_sources_readings_under_a_heading()
    {
        var log = new RecordingLog();
        var hardware = new SensorsCommand.HardwareListing("Hardware sensors (fake)",
        [
            R(HardwareKind.Gpu, "NVIDIA GeForce RTX 4080", "Voltage", "GPU Core Voltage", 0.95),
            R(HardwareKind.Cpu, "Intel Core i7-12700K", "Voltage", "CPU Core", 1.25),
        ]);
        using var console = new ConsoleCapture();

        SensorsCommand.WriteRaw(hardware, log);

        Assert.Equal(
            string.Join(Environment.NewLine,
                "",
                "Raw readings from Hardware sensors (fake):",
                "Cpu    Voltage     CPU Core                         1.25           Intel Core i7-12700K",
                "Gpu    Voltage     GPU Core Voltage                 0.95           NVIDIA GeForce RTX 4080",
                ""),
            console.Out);
        Assert.Empty(log.Entries);
    }

    [Fact]
    public void Raw_without_a_hardware_source_says_there_is_nothing_to_list()
    {
        var log = new RecordingLog();
        using var console = new ConsoleCapture();

        SensorsCommand.WriteRaw(new SensorsCommand.HardwareListing(null, null), log);

        Assert.Equal("", console.Out);
        Assert.Equal(["There is no hardware source (sensors: none), so --raw has no readings to list."], log.Entries);
    }
}
