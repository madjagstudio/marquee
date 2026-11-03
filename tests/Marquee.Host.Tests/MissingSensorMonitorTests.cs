using Marquee.Core.Sensors;
using Marquee.Core.Logging;
using Marquee.Host.Resources;
using Marquee.Host.Tests.TestSupport;

namespace Marquee.Host.Tests;

public class MissingSensorMonitorTests
{
    readonly ManualTime _time = new(DateTimeOffset.UnixEpoch);
    readonly ListLog _log = new();
    readonly SensorStore _store;
    readonly MissingSensorMonitor _monitor;

    public MissingSensorMonitorTests()
    {
        _store = new SensorStore(_time.GetUtcNow);
        _monitor = new MissingSensorMonitor(_log, _time);
    }

    void Configure(string source = "lhm (LibreHardwareMonitor)") =>
        _monitor.Configure(new Dictionary<string, string> { ["gpu.temp"] = source });

    void Evaluate() => _monitor.Evaluate(_store.Snapshot());
    void Advance(double seconds) => _time.Advance(TimeSpan.FromSeconds(seconds));
    string[] Warnings => _log.Entries.Where(x => x.StartsWith("warn: ", StringComparison.Ordinal)).ToArray();

    [Fact]
    public void Context_is_requested_only_for_new_warnings_and_problems_clear_on_recovery()
    {
        var calls = 0;
        string? suffix = null;
        var monitor = new MissingSensorMonitor(_log, _time, key =>
        {
            Assert.Equal("gpu.temp", key);
            calls++;
            return suffix;
        });
        monitor.Configure(new Dictionary<string, string> { ["gpu.temp"] = "lhm" });
        monitor.Evaluate(_store.Snapshot());
        Advance(29);
        monitor.Evaluate(_store.Snapshot());
        Assert.Empty(Warnings);
        Assert.Equal(0, calls);
        suffix = Strings.MissingHardwareFallback + " " + Strings.MissingGpuDriverChange(
            Strings.GpuDriverChangeDetail("GPU", "31.0", "32.0"));
        Advance(1);
        monitor.Evaluate(_store.Snapshot());
        monitor.Evaluate(_store.Snapshot());
        var warning = Assert.Single(Warnings);
        Assert.Contains("31.0", warning);
        Assert.Contains("32.0", warning);
        Assert.Contains("Shared Memory Support", warning);
        Assert.Equal(warning[6..], Assert.Single(monitor.Problems));
        Assert.Equal(1, calls);
        _store.Set("gpu.temp", 61, TimeSpan.FromSeconds(5));
        monitor.Evaluate(_store.Snapshot());
        Assert.Empty(monitor.Problems);
        Advance(5);
        monitor.Evaluate(_store.Snapshot());
        Advance(29);
        monitor.Evaluate(_store.Snapshot());
        Assert.Single(Warnings);
        suffix = null;
        Advance(1);
        monitor.Evaluate(_store.Snapshot());
        Assert.Equal(2, Warnings.Length);
        Assert.Equal(2, calls);
        Assert.DoesNotContain("driver", Assert.Single(monitor.Problems));
    }

    [Fact]
    public void Warns_once_after_grace_and_clears_when_a_fresh_value_arrives()
    {
        Assert.Equal(TimeSpan.FromSeconds(30), MissingSensorMonitor.Grace);
        Configure();
        Evaluate();
        Advance(29);
        Evaluate();
        Assert.Empty(_monitor.Problems);
        Advance(1);
        Evaluate();
        Evaluate();
        Assert.Equal(Strings.MissingSensor("gpu.temp", "lhm (LibreHardwareMonitor)", MissingSensorMonitor.Grace.TotalSeconds), Assert.Single(_monitor.Problems));
        Assert.Single(Warnings);
        _store.Set("gpu.temp", 31, TimeSpan.FromSeconds(5));
        Evaluate();
        Assert.Empty(_monitor.Problems);
        Advance(5);
        Evaluate();
        Advance(30);
        Evaluate();
        Assert.Single(_monitor.Problems);
        Assert.Equal(2, Warnings.Length);
    }

    [Fact]
    public void Configuration_starts_the_clock_but_reading_problems_does_not_evaluate_or_log()
    {
        Configure();
        Advance(30);
        Assert.Empty(_monitor.Problems);
        Assert.Empty(_monitor.Problems);
        Assert.Empty(Warnings);
        Assert.Equal(0, _time.PendingTimers);
        Evaluate();
        Assert.Single(_monitor.Problems);
        Assert.Single(Warnings);
    }

    [Fact]
    public void Keys_have_independent_episodes_and_problems_are_stable_ordinal_snapshots()
    {
        _monitor.Configure(new Dictionary<string, string>
        {
            ["gpu.temp"] = "lhm", ["custom.build"] = "HTTP", ["GPU.temp"] = "unknown source",
        });
        _store.Set("custom.build", "ok", TimeSpan.FromSeconds(10));
        Evaluate();
        Advance(10);
        Evaluate();
        Advance(20);
        Evaluate();
        var first = _monitor.Problems;
        Assert.Equal(new[] { Strings.MissingSensor("GPU.temp", "unknown source", MissingSensorMonitor.Grace.TotalSeconds), Strings.MissingSensor("gpu.temp", "lhm", MissingSensorMonitor.Grace.TotalSeconds) }, first);
        Advance(10);
        Evaluate();
        Assert.Equal(new[] { first[0], Strings.MissingSensor("custom.build", "HTTP", MissingSensorMonitor.Grace.TotalSeconds), first[1] }, _monitor.Problems);
        _store.Set("gpu.temp", 0);
        Evaluate();
        Assert.Equal(2, _monitor.Problems.Count);
        Assert.Equal(2, first.Count);
        Assert.Equal(3, Warnings.Length);
        // Even a caller casting to a mutable interface cannot change a published snapshot.
        if (first is IList<string> list)
            Assert.Throws<NotSupportedException>(() => list[0] = "changed");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Zero_and_text_without_a_ttl_stay_available(bool text)
    {
        Configure();
        if (text) _store.Set("gpu.temp", "ready");
        else _store.Set("gpu.temp", 0);
        Evaluate();
        Advance(86400);
        Evaluate();
        Assert.Empty(_monitor.Problems);
        Assert.Empty(Warnings);
    }

    [Fact]
    public void Expiry_is_inclusive_and_grace_starts_at_expiry()
    {
        Configure();
        _store.Set("gpu.temp", "fresh", TimeSpan.FromSeconds(5));
        Advance(4.999);
        Evaluate();
        Advance(0.001);
        Evaluate();
        Advance(29.999);
        Evaluate();
        Assert.Empty(_monitor.Problems);
        Advance(0.001);
        Evaluate();
        Assert.Single(_monitor.Problems);
    }

    [Fact]
    public void A_short_lived_reading_between_evaluations_recovers_and_uses_its_actual_expiry()
    {
        Configure();
        Advance(30);
        Evaluate();
        Assert.Single(Warnings);
        Advance(0.25);
        _store.Set("gpu.temp", 42, TimeSpan.FromSeconds(0.1));
        Advance(0.75);
        Assert.False(_store.Snapshot().TryGet("gpu.temp", out _));
        Evaluate();
        Assert.Empty(_monitor.Problems);
        Assert.Empty(_monitor.ProblemKeys);
        Advance(29.349);
        Evaluate();
        Assert.Empty(_monitor.Problems);
        Advance(0.001);
        Evaluate();
        Assert.Single(_monitor.Problems);
        Assert.Equal(["gpu.temp"], _monitor.ProblemKeys);
        Assert.Equal(2, Warnings.Length);
        Evaluate();
        Assert.Equal(2, Warnings.Length); // the same retained write cannot recover it again
    }

    [Fact]
    public async Task Published_snapshot_keeps_messages_and_keys_together_during_evaluation_and_clear()
    {
        Configure();
        Advance(30);
        Evaluate();
        var previous = _monitor.Snapshot;
        var writer = Task.Run(() =>
        {
            for (var i = 0; i < 1000; i++)
            {
                _monitor.Clear();
                Configure();
                Advance(30);
                Evaluate();
            }
        });
        for (var i = 0; i < 1000; i++)
        {
            var snapshot = _monitor.Snapshot;
            Assert.Equal(snapshot.Problems.Count, snapshot.ProblemKeys.Count);
            for (var j = 0; j < snapshot.Problems.Count; j++)
                Assert.Contains(snapshot.ProblemKeys[j], snapshot.Problems[j]);
        }
        await writer.WaitAsync(Wait.Timeout);
        _monitor.Clear();
        Assert.Empty(_monitor.Snapshot.Problems);
        Assert.Empty(_monitor.Snapshot.ProblemKeys);
        Assert.Single(previous.Problems);
        Assert.Equal(["gpu.temp"], previous.ProblemKeys);
        Assert.Throws<NotSupportedException>(() => ((IList<string>)previous.ProblemKeys)[0] = "changed");
    }

    [Fact]
    public void Same_tick_writes_with_different_expiries_use_the_latest_recovery_interval()
    {
        Configure();
        Advance(30);
        Evaluate();
        var writtenAt = _time.GetUtcNow();
        SensorSnapshot Reading(double ttl) => SensorSnapshot.Of(_time.GetUtcNow(),
            new Dictionary<string, SensorEntry>
            {
                ["gpu.temp"] = new(SensorValue.Of(42), writtenAt, writtenAt.AddSeconds(ttl), []),
            });
        Advance(2);
        _monitor.Evaluate(Reading(1)); // first write was already stale when observed
        Assert.Empty(_monitor.Problems);
        Advance(9);
        _monitor.Evaluate(Reading(10)); // same UpdatedAt, but a later expiry
        Advance(20); // 30 seconds since the first expiry, only 21 since the latest
        _monitor.Evaluate(Reading(10));
        Assert.Empty(_monitor.Problems);
        Advance(9);
        _monitor.Evaluate(Reading(10));
        Assert.Single(_monitor.Problems);
        Assert.Equal(2, Warnings.Length);
        _monitor.Evaluate(Reading(10));
        Assert.Equal(2, Warnings.Length); // an identical availability interval cannot recover twice
    }

    [Fact]
    public void Repeated_short_lived_readings_prevent_a_false_warning()
    {
        Configure();
        for (var i = 0; i < 60; i++)
        {
            Advance(0.25);
            _store.Set("gpu.temp", 42, TimeSpan.FromSeconds(0.1));
            Advance(0.75);
            Evaluate();
        }
        Assert.Empty(_monitor.Problems);
        Assert.Empty(Warnings);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    public void Writes_that_were_never_fresh_do_not_recover_a_warning(double ttl)
    {
        Configure();
        Advance(30);
        Evaluate();
        _store.Set("gpu.temp", 42, TimeSpan.FromSeconds(ttl));
        Evaluate();
        Assert.Single(_monitor.Problems);
        Assert.Single(Warnings);
    }

    [Fact]
    public void Logging_can_read_the_monitor_on_another_thread_without_holding_its_gate()
    {
        MissingSensorMonitor? monitor = null;
        var calls = 0;
        var log = new CallbackLog(() =>
        {
            var read = Task.Run(() => monitor!.Problems);
            Assert.True(read.Wait(TimeSpan.FromSeconds(5)), "Logging held the monitor gate.");
            Assert.Single(read.Result);
            calls++;
        });
        monitor = new MissingSensorMonitor(log, _time);
        monitor.Configure(new Dictionary<string, string> { ["gpu.temp"] = "lhm" });
        Advance(30);
        monitor.Evaluate(_store.Snapshot());
        Assert.Equal(1, calls);
    }

    sealed class CallbackLog(Action warn) : ILog
    {
        public void Info(string message) { }
        public void Warn(string message) => warn();
        public void Error(string message) { }
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    [InlineData(double.NegativeInfinity)]
    public void Non_finite_writes_do_not_recover_or_refresh_a_reading(double value)
    {
        Configure();
        _store.Set("gpu.temp", 31, TimeSpan.FromSeconds(5));
        Evaluate();
        Advance(4);
        _store.Set("gpu.temp", value, TimeSpan.FromHours(1));
        Advance(1);
        Evaluate();
        Advance(30);
        Evaluate();
        Assert.Single(_monitor.Problems);
        _store.Set("gpu.temp", value);
        Evaluate();
        Assert.Single(_monitor.Problems);
        Assert.Single(Warnings);
    }

    [Fact]
    public void Recovery_before_the_deadline_resets_the_grace_period()
    {
        Configure();
        Advance(29);
        _store.Set("gpu.temp", 31, TimeSpan.FromSeconds(1));
        Evaluate();
        Advance(1);
        Evaluate();
        Advance(29);
        Evaluate();
        Assert.Empty(Warnings);
        Advance(1);
        Evaluate();
        Assert.Single(Warnings);
    }

    [Fact]
    public void Unchanged_configuration_preserves_grace_and_an_existing_warning()
    {
        Configure();
        Advance(29);
        Configure();
        Advance(1);
        Evaluate();
        var warned = _monitor.Problems;
        Configure();
        Assert.Equal(warned, _monitor.Problems);
        Advance(30);
        Evaluate();
        Assert.Single(Warnings);
    }

    [Fact]
    public void Changed_source_restarts_grace_and_clears_the_old_warning()
    {
        Configure();
        Advance(30);
        Evaluate();
        Configure("hwinfo (HWiNFO)");
        Assert.Empty(_monitor.Problems);
        Advance(29);
        Evaluate();
        Assert.Empty(_monitor.Problems);
        Advance(1);
        Evaluate();
        Assert.Contains("hwinfo", Assert.Single(_monitor.Problems));
        Assert.Equal(2, Warnings.Length);
    }

    [Fact]
    public void Removal_drops_state_and_readding_a_key_starts_a_new_episode()
    {
        Configure();
        Advance(30);
        Evaluate();
        _monitor.Configure(new Dictionary<string, string>());
        Assert.Empty(_monitor.Problems);
        Advance(30);
        Evaluate();
        Assert.Single(Warnings);
        Configure();
        Evaluate();
        Assert.Empty(_monitor.Problems);
        Advance(30);
        Evaluate();
        Assert.Equal(2, Warnings.Length);
    }

    [Fact]
    public void Clear_removes_configuration_and_leaves_old_snapshots_intact()
    {
        Configure();
        Advance(30);
        Evaluate();
        var previous = _monitor.Problems;
        _monitor.Clear();
        Assert.Empty(_monitor.Problems);
        Advance(30);
        Evaluate();
        Assert.Empty(_monitor.Problems);
        Assert.Single(previous);
        Assert.Single(Warnings);
        Configure();
        Evaluate();
        Assert.Empty(_monitor.Problems);
        Advance(30);
        Evaluate();
        Assert.Equal(2, Warnings.Length);
    }

    [Fact]
    public void Configuration_copies_keys_and_sources_from_the_callers_dictionary()
    {
        var required = new Dictionary<string, string> { ["gpu.temp"] = "lhm" };
        _monitor.Configure(required);
        required["gpu.temp"] = "hwinfo";
        required.Clear();
        Advance(30);
        Evaluate();
        Assert.Equal(Strings.MissingSensor("gpu.temp", "lhm", MissingSensorMonitor.Grace.TotalSeconds), Assert.Single(_monitor.Problems));
    }

    [Fact]
    public void Wall_clock_adjustments_do_not_change_the_monotonic_grace_period()
    {
        var time = new AdjustableWallTime(_time);
        var store = new SensorStore(time.GetUtcNow);
        var monitor = new MissingSensorMonitor(_log, time);
        monitor.Configure(new Dictionary<string, string> { ["custom.build"] = "HTTP" });
        time.Offset = TimeSpan.FromDays(1);
        monitor.Evaluate(store.Snapshot());
        Assert.Empty(monitor.Problems);
        Advance(29);
        monitor.Evaluate(store.Snapshot());
        Assert.Empty(monitor.Problems);
        time.Offset = TimeSpan.FromDays(-1);
        Advance(1);
        monitor.Evaluate(store.Snapshot());
        Assert.Single(monitor.Problems);
        Assert.Single(Warnings);
    }

    [Fact]
    public void Adding_a_key_preserves_existing_grace_and_starts_its_own()
    {
        Configure();
        Advance(20);
        _monitor.Configure(new Dictionary<string, string>
        {
            ["gpu.temp"] = "lhm (LibreHardwareMonitor)", ["custom.build"] = "HTTP (disabled)",
        });
        Advance(10);
        Evaluate();
        Assert.Contains("gpu.temp", Assert.Single(_monitor.Problems));
        Advance(20);
        Evaluate();
        Assert.Equal(2, _monitor.Problems.Count);
        Assert.Contains("HTTP (disabled)", _monitor.Problems[0]);
        Assert.Equal(2, Warnings.Length);
    }

    sealed class AdjustableWallTime(ManualTime elapsed) : TimeProvider
    {
        public TimeSpan Offset { get; set; }
        public override DateTimeOffset GetUtcNow() => elapsed.GetUtcNow() + Offset;
        public override long TimestampFrequency => elapsed.TimestampFrequency;
        public override long GetTimestamp() => elapsed.GetTimestamp();
    }
}
