using Marquee.Core.Sensors;
using Marquee.Host.Resources;
using Marquee.Host.Tests.TestSupport;

namespace Marquee.Host.Tests;

public class EngineHardwareFallbackTests : IDisposable
{
    const string Layout = """
        canvas: { orientation: landscape }
        widgets:
          - { type: value, at: [0, 0], size: [200, 80], source: gpu.temp }
          - { type: value, at: [200, 0], size: [200, 80], source: gpu.load }
        """;

    readonly TempDir _dir = new();
    readonly TempTheme _theme = new(Layout);
    readonly ManualTime _time = new(DateTimeOffset.UnixEpoch);
    readonly ListLog _log = new();
    readonly FallbackHardwareProviderTests.FakeProvider _lhm = new();
    readonly FallbackHardwareProviderTests.FakeProvider _hwinfo = new();

    EngineSettings Settings => new()
    {
        ThemeFolder = _theme.Folder, Sink = _dir.Path, Sensors = "lhm",
        ClaudeSessions = false, ClaudeUsage = false, Codex = false, GameFps = false,
    };

    FakeServices Services(ControlledPolls hardware) => new(_dir.File("unused.json"))
    {
        HardwareProvider = (source, _) => source == "lhm" ? hardware : null,
    };

    ControlledPolls Hardware() => new(new FallbackHardwareProvider(_lhm, _hwinfo, _log, _time));

    static double Number(SensorStore store, string key)
    {
        Assert.True(store.Snapshot().TryGet(key, out var value));
        return Assert.IsType<double>(value.Number);
    }

    [Fact]
    public void Fallback_temperature_and_primary_load_reach_the_store_and_the_rendered_frame()
    {
        _lhm.Values["gpu.load"] = 25;
        _hwinfo.Values["gpu.load"] = 99;
        _hwinfo.Values["gpu.temp"] = 61;
        using var hardware = Hardware();
        var services = Services(hardware);
        using var engine = new MarqueeEngine(Settings, _log, services, _time);
        Assert.True(engine.Start(liveRendering: false));
        hardware.WaitForFirstPoll();
        Assert.Equal(61, Number(engine.Sensors, "gpu.temp"));
        Assert.Equal(25, Number(engine.Sensors, "gpu.load"));
        byte[]? actual = null;
        engine.FrameRendered += frame => { using var data = frame.Encode(); actual = data.ToArray(); };
        Assert.Equal(1, engine.RenderFrames(1));
        Assert.Equal(1, services.LastDevice.FramesPushed);

        var expectedServices = new FakeServices(_dir.File("unused-expected.json"));
        using var expected = new MarqueeEngine(Settings with { Sensors = "none" }, new ListLog(), expectedServices, _time);
        expected.Sensors.Set("gpu.temp", 61);
        expected.Sensors.Set("gpu.load", 25);
        byte[]? reference = null;
        expected.FrameRendered += frame => { using var data = frame.Encode(); reference = data.ToArray(); };
        Assert.True(expected.Start(liveRendering: false));
        Assert.Equal(1, expected.RenderFrames(1));
        Assert.NotNull(actual);
        Assert.NotNull(reference);
        Assert.Equal(reference, actual);
        expected.Sensors.Set("gpu.temp", 48);
        Assert.Equal(1, expected.RenderFrames(1));
        Assert.False(actual.SequenceEqual(reference!)); // the comparison observes the bound value, not an empty frame
    }

    [Fact]
    public void Repeated_polls_log_each_transition_once_and_either_fresh_source_prevents_missing_warnings()
    {
        _lhm.Values["gpu.load"] = 25;
        _hwinfo.Values["gpu.load"] = 99;
        _hwinfo.Values["gpu.temp"] = 61;
        using var hardware = Hardware();
        using var engine = new MarqueeEngine(Settings, _log, Services(hardware), _time);
        engine.Pause();
        Assert.True(engine.Start());
        hardware.WaitForFirstPoll();
        for (var i = 0; i < 40; i++)
        {
            hardware.PollNow();
            _time.Advance(TimeSpan.FromSeconds(1));
        }
        Assert.Equal(61, Number(engine.Sensors, "gpu.temp"));
        Assert.Equal(25, Number(engine.Sensors, "gpu.load"));
        Assert.Equal(1, _log.Entries.Count(line => line == "info: " + Strings.HardwareFallbackActivated("gpu.temp")));
        hardware.PollNow(() => _lhm.Values["gpu.temp"] = 48);
        for (var i = 0; i < 40; i++)
        {
            hardware.PollNow();
            _time.Advance(TimeSpan.FromSeconds(1));
        }
        Assert.Equal(48, Number(engine.Sensors, "gpu.temp"));
        Assert.Equal(1, _log.Entries.Count(line => line == "info: " + Strings.HardwarePrimaryRestored("gpu.temp")));
        Assert.DoesNotContain(_log.Entries, line => line.StartsWith("warn: ", StringComparison.Ordinal));
        Assert.Empty(engine.MissingSensorProblems);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Unavailable_fallback_warns_at_30_seconds_with_only_supplied_startup_context(bool changed)
    {
        _lhm.Values["gpu.load"] = 25;
        _hwinfo.Throw = true;
        using var hardware = Hardware();
        var services = Services(hardware);
        if (changed) services.DriverChanges = [new("Radeon", "31.0", "32.0")];
        using var engine = new MarqueeEngine(Settings, _log, services, _time);
        engine.Pause();
        Assert.True(engine.Start());
        await engine.DriverCheck.WaitAsync(Wait.Timeout);
        hardware.WaitForFirstPoll();
        for (var i = 0; i < 29; i++)
        {
            hardware.PollNow();
            _time.Advance(TimeSpan.FromSeconds(1));
        }
        Assert.Empty(engine.MissingSensorProblems);
        Assert.DoesNotContain(_log.Entries, line => line.StartsWith("warn: ", StringComparison.Ordinal));
        hardware.PollNow();
        _time.Advance(TimeSpan.FromSeconds(1));
        var warning = Assert.Single(engine.MissingSensorProblems);
        Assert.Contains("gpu.temp", warning);
        Assert.Contains("Shared Memory Support", warning);
        Assert.Equal(changed, warning.Contains("Radeon: 31.0 -> 32.0", StringComparison.Ordinal));
        Assert.Equal(changed, warning.Contains("driver change", StringComparison.Ordinal));
        for (var i = 0; i < 35; i++)
        {
            hardware.PollNow();
            _time.Advance(TimeSpan.FromSeconds(1));
        }
        Assert.Single(_log.Entries, line => line.StartsWith("warn: ", StringComparison.Ordinal));
        _time.Advance(ProviderRunner.MaxRetry); // the unavailable fallback has its own capped retry schedule
        hardware.PollNow(() => { _hwinfo.Throw = false; _hwinfo.Values["gpu.temp"] = 61; });
        _time.Advance(TimeSpan.FromSeconds(1));
        Assert.Empty(engine.MissingSensorProblems);
    }

    public void Dispose()
    {
        _theme.Dispose();
        _dir.Dispose();
    }

    // The engine runner performs the first real poll. Subsequent polls are explicitly driven by the test, serialized
    // with that first poll so fake time and source edits cannot race the composite's state.
    sealed class ControlledPolls(ISensorProvider inner) : ISensorProvider
    {
        readonly object _gate = new();
        SensorStore? _store;
        public string Name => inner.Name;
        public TimeSpan Interval => TimeSpan.FromDays(1);
        public void Poll(SensorStore store)
        {
            lock (_gate)
            {
                inner.Poll(store);
                _store = store;
            }
        }
        public void WaitForFirstPoll() => Assert.True(Wait.Until(() => { lock (_gate) return _store is not null; }));
        public void PollNow(Action? edit = null)
        {
            lock (_gate)
            {
                edit?.Invoke();
                inner.Poll(_store!);
            }
        }
        public void Dispose() { lock (_gate) inner.Dispose(); }
    }
}
