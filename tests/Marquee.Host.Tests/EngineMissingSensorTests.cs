using Marquee.Core.Devices;
using Marquee.Core.Config;
using Marquee.Core.Themes;
using Marquee.Host.Resources;
using Marquee.Host.Tests.TestSupport;

namespace Marquee.Host.Tests;

public class EngineMissingSensorTests : IDisposable
{
    const string Layout = """
        canvas: { orientation: landscape }
        widgets:
          - { type: value, at: [0, 0], size: [200, 40], source: gpu.temp }
          - { type: text, at: [0, 40], size: [200, 40], text: "{custom.build} {now|time:HH:mm}" }
        """;

    readonly TempDir _dir = new();
    readonly TempTheme _theme = new(Layout);
    readonly ManualTime _time = new(DateTimeOffset.Parse("2026-11-03T00:00:00Z"));
    readonly ListLog _log = new();
    readonly FakeServices _services;
    readonly EngineSettings _settings;

    public EngineMissingSensorTests()
    {
        _services = new FakeServices(_dir.File("claude-limits.json"));
        _settings = new EngineSettings
        {
            ThemeFolder = _theme.Folder, Sensors = "lhm", Sink = _dir.Path,
            ClaudeSessions = false, ClaudeUsage = false, Codex = false, GameFps = false,
        };
    }

    public void Dispose()
    {
        _theme.Dispose();
        _dir.Dispose();
    }

    MarqueeEngine Engine() => new(_settings, _log, _services, _time);
    void Advance(int seconds) => _time.Advance(TimeSpan.FromSeconds(seconds));
    string[] Warnings => _log.Entries.Where(entry => entry.StartsWith("warn: ", StringComparison.Ordinal)).ToArray();

    [Fact]
    public async Task Driver_check_deadline_discards_late_results_and_never_retries()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var returned = new ManualResetEventSlim();
        // Started by the reader itself, so it times the check and not the engine's startup.
        var clock = new System.Diagnostics.Stopwatch();
        _services.BeforeDriverCheck = () => { clock.Start(); entered.Set(); release.Wait(); returned.Set(); };
        _services.DriverChanges = [new("Radeon", "31", "32")];
        using var engine = new MarqueeEngine(_settings, _log, _services, _time)
        {
            DriverCheckTimeout = TimeSpan.FromMilliseconds(100),
        };
        try
        {
            Assert.True(engine.Start(liveRendering: false));
            Assert.True(entered.Wait(Wait.Timeout));
            await engine.DriverCheck.WaitAsync(Wait.Timeout);
            // Well under the 5 s default, so it was this test's 100 ms deadline that ended the check.
            Assert.True(clock.Elapsed < TimeSpan.FromSeconds(4), $"the check took {clock.Elapsed} to give up");
            Assert.Empty(engine.GpuDriverChanges);
            Assert.Single(Warnings, line => line.Contains("Could not check GPU driver changes"));
            Assert.Equal(1, engine.RenderFrames(1));
            engine.Stop();
            Assert.True(engine.Start(liveRendering: false));
            Assert.Equal(1, _services.DriverChecks);
        }
        finally
        {
            release.Set();
            Assert.True(returned.Wait(Wait.Timeout));
        }
        Assert.Empty(engine.GpuDriverChanges);
    }

    [Fact]
    public async Task Failed_driver_diagnostics_do_not_stop_rendering_or_retry_within_the_same_engine()
    {
        _services.DriverCheckFault = new UnauthorizedAccessException("history denied");
        using var engine = Engine();
        Assert.Equal(0, _services.DriverChecks);
        Assert.True(engine.Start(liveRendering: false));
        await engine.DriverCheck.WaitAsync(Wait.Timeout);
        Assert.Equal(1, engine.RenderFrames(1));
        Assert.Empty(engine.GpuDriverChanges);
        Assert.Contains("warn: Could not check GPU driver changes: history denied", _log.Entries);
        Assert.True(engine.Apply(_settings with { FpsOverride = 10 }));
        engine.Stop();
        Assert.True(engine.Start(liveRendering: false));
        Assert.Equal(1, engine.RenderFrames(1));
        Assert.Equal(1, _services.DriverChecks);
    }

    [Fact]
    public async Task Start_and_warnings_do_not_wait_for_a_blocked_driver_reader()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        _services.BeforeDriverCheck = () => { entered.Set(); release.Wait(); };
        _services.DriverChanges = [new("Radeon", "31", "32")];
        // No check timeout: the reader stays blocked until cleanup, so Start and Stop can only finish by not waiting
        // for it at all.
        using var engine = new MarqueeEngine(_settings, _log, _services, _time)
        {
            DriverCheckTimeout = System.Threading.Timeout.InfiniteTimeSpan,
        };
        engine.Pause();
        var start = Task.Run(() => engine.Start());
        Task stop = Task.CompletedTask;
        try
        {
            Assert.True(entered.Wait(Wait.Timeout));
            Assert.True(await start.WaitAsync(Wait.Timeout));
            Assert.Empty(engine.GpuDriverChanges);
            // Off the test thread and bounded, so warnings that waited for the reader fail here instead of hanging.
            var problems = await Task.Run(() =>
            {
                Advance(30);
                return engine.MissingSensorProblems;
            }).WaitAsync(Wait.Timeout);
            var warning = Assert.Single(problems, line => line.Contains("gpu.temp"));
            Assert.DoesNotContain("driver change", warning);
            Assert.False(engine.DriverCheck.IsCompleted);
            Assert.Equal(1, _services.DriverChecks);
            stop = Task.Run(engine.Stop);
            await stop.WaitAsync(Wait.Timeout);
            Assert.False(engine.DriverCheck.IsCompleted);
            Assert.Equal(1, _services.DriverChecks);
        }
        finally
        {
            release.Set();
            await start.WaitAsync(Wait.Timeout);
            await stop.WaitAsync(Wait.Timeout);
            await engine.DriverCheck.WaitAsync(Wait.Timeout);
        }
    }

    [Fact]
    public async Task Startup_context_survives_reload_apply_pause_and_restart_but_none_has_no_driver_guidance()
    {
        var changes = new List<GpuDriverChange> { new("Radeon", "31", "32"), new("Intel", "10", "11") };
        _services.DriverChanges = changes;
        using var engine = Engine();
        engine.Pause();
        Assert.True(engine.Start());
        await engine.DriverCheck.WaitAsync(Wait.Timeout);
        Assert.Equal(1, _services.DriverChecks);
        changes.Clear(); // saved history (or a mutable service result) cannot consume this startup's evidence
        Assert.Equal(2, engine.GpuDriverChanges.Count);
        Assert.Throws<NotSupportedException>(() => ((IList<GpuDriverChange>)engine.GpuDriverChanges).Clear());
        Advance(29);
        Assert.Empty(Warnings);
        Advance(1);
        var warning = Assert.Single(engine.MissingSensorProblems, line => line.Contains("gpu.temp", StringComparison.Ordinal));
        Assert.Contains("Radeon: 31 -> 32; Intel: 10 -> 11", warning);
        Assert.Contains("it may be the cause", warning);
        Assert.Contains("Shared Memory Support", warning);
        Assert.Contains("warn: " + warning, _log.Entries); // the tray receives the same explanation as the log
        Assert.DoesNotContain("driver", engine.MissingSensorProblems.Single(line => line.Contains("custom.build", StringComparison.Ordinal)));

        using var failed = new ManualResetEventSlim();
        engine.ThemeFailed += _ => failed.Set();
        _theme.Write(TempTheme.Broken);
        Assert.True(failed.Wait(Wait.Timeout));
        Advance(30);
        Assert.Contains(warning, engine.MissingSensorProblems); // last good requirements survive a failed reload
        Assert.Equal(2, Warnings.Length);
        Reload(engine, Layout.Replace("gpu.temp", "cpu.temp", StringComparison.Ordinal));
        Assert.DoesNotContain(warning, engine.MissingSensorProblems);
        Advance(30);
        Assert.DoesNotContain(engine.MissingSensorProblems, line => line.Contains("driver", StringComparison.Ordinal));
        Reload(engine, Layout);
        var none = _settings with { Sensors = "none" };
        Assert.True(engine.Apply(none));
        Advance(29);
        Assert.Single(engine.MissingSensorProblems);
        Advance(1);
        var disabled = engine.MissingSensorProblems.Single(line => line.Contains("gpu.temp", StringComparison.Ordinal));
        Assert.Contains("hardware sensors disabled", disabled);
        Assert.DoesNotContain("driver", disabled);
        Assert.DoesNotContain("HWiNFO", disabled);
        engine.Resume();
        engine.Pause();
        engine.Stop();
        Assert.True(engine.Start());
        await engine.DriverCheck.WaitAsync(Wait.Timeout);
        Assert.Equal(1, _services.DriverChecks);
        Assert.Equal(2, engine.GpuDriverChanges.Count);
        engine.Stop();
        using var nextStartup = Engine();
        nextStartup.Pause();
        Assert.True(nextStartup.Start());
        await nextStartup.DriverCheck.WaitAsync(Wait.Timeout);
        Assert.Equal(2, _services.DriverChecks);
        Assert.Empty(nextStartup.GpuDriverChanges);
    }

    [Fact]
    public void Missing_theme_keys_warn_at_30_seconds_without_rendering_or_status_reads_and_recover_independently()
    {
        using var engine = Engine();
        engine.Pause();
        Assert.True(engine.Start());
        Assert.True(SpinWait.SpinUntil(() => _services.Providers.Single().Polls > 0, Wait.Timeout));
        Assert.Empty(engine.ProviderProblems); // successful polling can still supply no readings
        Advance(29);
        Assert.Empty(Warnings);
        Advance(1);
        Assert.Equal(2, Warnings.Length);
        Assert.Contains(Warnings, line => line.Contains("gpu.temp", StringComparison.Ordinal));
        Assert.Contains(Warnings, line => line.Contains("custom.build", StringComparison.Ordinal));
        Assert.DoesNotContain(Warnings, line => line.Contains("gpu.power", StringComparison.Ordinal) || line.Contains("'now'", StringComparison.Ordinal));
        Assert.Equal(2, engine.MissingSensorProblems.Count);
        Advance(60);
        Assert.Equal(2, Warnings.Length);

        engine.Sensors.Set("gpu.temp", 42, TimeSpan.FromSeconds(5));
        Advance(1);
        Assert.Contains("custom.build", Assert.Single(engine.MissingSensorProblems));
        engine.Sensors.Set("custom.build", "ready");
        Advance(1);
        Assert.Empty(engine.MissingSensorProblems);
    }

    [Fact]
    public void Initial_snapshot_and_hardware_ttl_share_the_injected_clock()
    {
        using var engine = Engine();
        engine.Sensors.Set("gpu.temp", 42, TimeSpan.FromSeconds(5));
        engine.Sensors.Set("custom.build", "ready");
        engine.Pause();
        Assert.True(engine.Start());
        Advance(4);
        Assert.True(engine.Sensors.Snapshot().TryGet("gpu.temp", out _));
        Advance(1); // first stale evaluation starts a new grace period
        Assert.False(engine.Sensors.Snapshot().TryGet("gpu.temp", out _));
        Advance(29);
        Assert.Empty(Warnings);
        Advance(1);
        Assert.Equal(Problem("gpu.temp"), Assert.Single(engine.MissingSensorProblems));
        Assert.Single(Warnings);
        engine.Sensors.Set("gpu.temp", 43, TimeSpan.FromSeconds(5));
        Advance(1);
        Assert.Empty(engine.MissingSensorProblems);
        Advance(4);
        Advance(30);
        Assert.Equal(2, Warnings.Length); // another absence episode can warn again
    }

    [Fact]
    public void Watcher_reload_preserves_episodes_removes_old_keys_and_graces_new_keys()
    {
        using var engine = Engine();
        engine.Pause();
        Assert.True(engine.Start());
        Advance(20);
        Reload(engine, Layout + "\n# unchanged during grace\n");
        Advance(9);
        Assert.Empty(Warnings);
        Advance(1);
        Assert.Equal(2, Warnings.Length);
        Reload(engine, Layout + "\n# unchanged after warning\n");
        Advance(30);
        Assert.Equal(2, Warnings.Length);

        Reload(engine, Layout.Replace("gpu.temp", "gpu.power", StringComparison.Ordinal));
        Assert.Equal(Problem("custom.build"), Assert.Single(engine.MissingSensorProblems));
        Advance(29);
        Assert.Equal(2, Warnings.Length);
        Advance(1);
        Assert.Equal(new[] { Problem("custom.build"), Problem("gpu.power") }, engine.MissingSensorProblems);
        Assert.Equal(3, Warnings.Length);
        Reload(engine, TempTheme.Fill("#000000"));
        Assert.Empty(engine.MissingSensorProblems);
        Advance(60);
        Assert.Equal(3, Warnings.Length);
    }

    [Fact]
    public void Failed_watcher_reload_and_failed_Apply_keep_the_last_good_keys_and_sources()
    {
        using var broken = new TempTheme(TempTheme.Broken);
        using var engine = Engine();
        engine.Pause();
        Assert.True(engine.Start());
        Advance(20);
        var failures = 0;
        engine.ThemeFailed += _ => Interlocked.Increment(ref failures);
        _theme.Write(TempTheme.Broken);
        Assert.True(Wait.Until(() => Volatile.Read(ref failures) > 0));
        Assert.False(engine.Apply(_settings with { ThemeFolder = broken.Folder, Sensors = "hwinfo" }));
        Advance(10);
        Assert.Equal(new[] { Problem("custom.build"), Problem("gpu.temp") }, engine.MissingSensorProblems);
        Assert.Equal(2, Warnings.Length);
        Reload(engine, Layout);
        Advance(30);
        Assert.Equal(2, Warnings.Length);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Apply_recomputes_sources_after_replacing_the_theme_or_screen(bool replaceScreen)
    {
        using var nextTheme = new TempTheme(Layout.Replace("gpu.temp", "gpu.power", StringComparison.Ordinal));
        using var engine = Engine();
        engine.Pause();
        Assert.True(engine.Start());
        Advance(30);
        var next = _settings with
        {
            ThemeFolder = nextTheme.Folder, Sensors = "hwinfo",
            Orientation = replaceScreen ? Orientation.Portrait : Orientation.Landscape,
        };
        Assert.True(engine.Apply(next));
        Assert.Equal(Problem("custom.build"), Assert.Single(engine.MissingSensorProblems));
        Advance(29);
        Assert.Equal(2, Warnings.Length);
        Advance(1);
        Assert.Contains(Problem("gpu.power", next), engine.MissingSensorProblems);
        Assert.Equal(3, Warnings.Length);
    }

    [Fact]
    public void Source_switches_reset_only_changed_sources_and_leave_persistent_values_to_expire()
    {
        using var engine = Engine();
        engine.Pause();
        Assert.True(engine.Start());
        Advance(30);
        var hwinfo = _settings with { Sensors = "hwinfo" };
        Assert.True(engine.Apply(hwinfo));
        Assert.Equal(Problem("custom.build"), Assert.Single(engine.MissingSensorProblems));
        Advance(29);
        Assert.Equal(2, Warnings.Length);
        Advance(1);
        Assert.Contains(Problem("gpu.temp", hwinfo), engine.MissingSensorProblems);
        Assert.Equal(3, Warnings.Length);

        engine.Sensors.Set("gpu.temp", 42, TimeSpan.FromSeconds(5));
        engine.Sensors.Set("custom.build", "ready");
        engine.Sensors.Set("claude.five_hour.pct", 12);
        Advance(1);
        Assert.Empty(engine.MissingSensorProblems);
        var none = hwinfo with { Sensors = "none" };
        Assert.True(engine.Apply(none));
        Assert.True(engine.Sensors.Snapshot().TryGet("gpu.temp", out _));
        Assert.True(engine.Sensors.Snapshot().TryGet("custom.build", out _));
        Assert.True(engine.Sensors.Snapshot().TryGet("claude.five_hour.pct", out _));
        Advance(1); // fresh value is still valid after a source switch
        Advance(3); // TTL runs out
        Assert.False(engine.Sensors.Snapshot().TryGet("gpu.temp", out _));
        Advance(29);
        Assert.Empty(engine.MissingSensorProblems);
        Advance(1);
        Assert.Equal(Problem("gpu.temp", none), Assert.Single(engine.MissingSensorProblems));
        Assert.Equal(4, Warnings.Length);
    }

    [Fact]
    public async Task Reload_during_a_source_change_uses_the_latest_keys_and_final_applied_sources()
    {
        using var changing = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var engine = Engine();
        engine.Pause();
        Assert.True(engine.Start());
        Advance(30);
        _services.ConfigureProvider = provider =>
        {
            if (provider.Name != "hwinfo") return;
            changing.Set();
            Assert.True(release.Wait(Wait.Timeout));
        };
        var next = _settings with { Sensors = "hwinfo" };
        var apply = Task.Run(() => engine.Apply(next));
        try
        {
            Assert.True(changing.Wait(Wait.Timeout));
            Reload(engine, Layout.Replace("gpu.temp", "gpu.power", StringComparison.Ordinal));
        }
        finally { release.Set(); }
        Assert.True(await apply.WaitAsync(Wait.Timeout));
        Advance(30);
        Assert.Equal(new[] { Problem("custom.build", next), Problem("gpu.power", next) }, engine.MissingSensorProblems);
        Reload(engine, Layout.Replace("gpu.temp", "gpu.power", StringComparison.Ordinal) + "\n# after Apply\n");
        Advance(30);
        Assert.Equal(3, Warnings.Length);
    }

    [Fact]
    public void Provider_exceptions_and_missing_keys_recover_independently()
    {
        _services.ConfigureProvider = provider => provider.Fault = new IOException("driver unavailable");
        using var engine = Engine();
        engine.Pause();
        Assert.True(engine.Start());
        Assert.True(SpinWait.SpinUntil(() => engine.ProviderProblems.Count == 1, Wait.Timeout));
        Assert.Equal("lhm failed: driver unavailable", Assert.Single(engine.ProviderProblems));
        Advance(30);
        Assert.Equal(2, engine.MissingSensorProblems.Count);
        engine.Sensors.Set("gpu.temp", 42);
        Advance(1);
        Assert.Equal(Problem("custom.build"), Assert.Single(engine.MissingSensorProblems));
        Assert.Single(engine.ProviderProblems);
        _services.Providers.Single().Fault = null;
        Assert.True(SpinWait.SpinUntil(() => engine.ProviderProblems.Count == 0, Wait.Timeout));
        Assert.Equal(Problem("custom.build"), Assert.Single(engine.MissingSensorProblems));
    }

    [Fact]
    public void Pause_and_resume_keep_the_same_timer_and_absence_episode()
    {
        using var engine = Engine();
        Assert.True(engine.Start());
        Assert.Equal(1, _time.PendingTimers);
        Advance(20);
        engine.Pause();
        Advance(10);
        Assert.Equal(2, Warnings.Length);
        engine.Resume();
        Assert.Equal(1, _time.PendingTimers);
        Advance(30);
        Assert.Equal(2, Warnings.Length);
        engine.Pause();
        engine.Sensors.Set("gpu.temp", 42);
        Advance(1);
        Assert.Equal(Problem("custom.build"), Assert.Single(engine.MissingSensorProblems));
    }

    [Fact]
    public void Stop_start_gets_a_new_grace_period_and_old_callbacks_cannot_warn()
    {
        using var engine = Engine();
        engine.Pause();
        Assert.True(engine.Start());
        Advance(30);
        var oldCallbacks = _time.CaptureCallbacks();
        engine.Stop();
        Assert.Empty(engine.MissingSensorProblems);
        Assert.Equal(0, _time.PendingTimers);
        Advance(60);
        oldCallbacks();
        Assert.Equal(2, Warnings.Length);
        Assert.True(engine.Start());
        Assert.Equal(1, _time.PendingTimers);
        oldCallbacks();
        Advance(29);
        Assert.Empty(engine.MissingSensorProblems);
        Advance(1);
        Assert.Equal(4, Warnings.Length);
        engine.Dispose();
        oldCallbacks();
        Assert.Empty(engine.MissingSensorProblems);
        Assert.Equal(0, _time.PendingTimers);
    }

    [Fact]
    public async Task Dispose_completes_while_a_log_write_is_blocked_and_suppresses_remaining_warnings()
    {
        using var entered = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        using var engine = Engine();
        engine.Pause();
        Assert.True(engine.Start());
        var callbacks = _time.CaptureCallbacks();
        var warningCalls = 0;
        // Record the accepted warning before blocking its write, so completion of that in-flight call
        // cannot be confused with a new warning after disposal.
        _log.AfterWarn = _ =>
        {
            if (Interlocked.Increment(ref warningCalls) != 1) return;
            entered.Set();
            Assert.True(release.Wait(Wait.Timeout));
        };
        var evaluation = Task.Run(() => Advance(30));
        Task dispose = Task.CompletedTask;
        Task overlapping = Task.CompletedTask;
        try
        {
            Assert.True(entered.Wait(Wait.Timeout));
            overlapping = Task.Run(callbacks);
            dispose = Task.Run(engine.Dispose);
            await dispose.WaitAsync(Wait.Timeout);
            Assert.False(engine.IsRunning);
            Assert.False(evaluation.IsCompleted); // the logger is still blocked, but disposal finished
            Assert.Single(Warnings);
            callbacks();
            Assert.Equal(1, Volatile.Read(ref warningCalls));
        }
        finally { release.Set(); }
        await Task.WhenAll(evaluation, overlapping, dispose).WaitAsync(Wait.Timeout);
        Assert.Single(Warnings);
        callbacks();
        Advance(60);
        Assert.Single(Warnings);
        Assert.Equal(1, Volatile.Read(ref warningCalls));
        Assert.Empty(engine.MissingSensorProblems);
        Assert.Equal(0, _time.PendingTimers);
    }

    [Theory]
    [InlineData("screen")]
    [InlineData("theme")]
    [InlineData("provider")]
    public void Failed_startup_has_no_timer_or_problems_and_can_restart(string failure)
    {
        if (failure == "screen") _services.Device = _ => null;
        if (failure == "theme") _theme.Write(TempTheme.Broken);
        if (failure == "provider") _services.ConfigureProvider = _ => throw new IOException("startup failed");
        using var engine = Engine();
        engine.Pause();
        Assert.False(engine.Start());
        Advance(60);
        Assert.Equal(0, _time.PendingTimers);
        Assert.Empty(engine.MissingSensorProblems);
        Assert.Empty(Warnings);
        _services.Device = _ => new RecordingDevice();
        _services.ConfigureProvider = null;
        _theme.Write(Layout);
        Assert.True(engine.Start());
        Advance(29);
        Assert.Empty(Warnings);
        Advance(1);
        Assert.Equal(2, Warnings.Length);
    }

    [Fact]
    public void Bounded_frames_do_not_create_a_timer_or_advance_the_diagnostic_clock()
    {
        using var engine = new MarqueeEngine(_settings with { FpsOverride = 1 }, _log, _services, _time);
        var started = _time.GetUtcNow();
        Assert.True(engine.Start(liveRendering: false));
        Assert.Equal(0, _time.PendingTimers);
        Assert.Equal(35, engine.RenderFrames(35)); // 34 seconds of synthetic render time
        Assert.Equal(started, _time.GetUtcNow());
        Advance(60);
        Assert.Empty(Warnings);
        Assert.Empty(engine.MissingSensorProblems);
        engine.Stop();
        Assert.Equal(0, _time.PendingTimers);
    }

    [Fact]
    public void Only_visible_content_reaches_the_monitor_while_editor_discovery_keeps_hidden_keys()
    {
        _theme.Write("""
            canvas: { orientation: landscape }
            background:
              - shader: heat.sksl
                uniforms: { heat: "custom.heat / 100" }
              - shader: heat.sksl
                hidden: true
                uniforms: { heat: "custom.hidden_heat / 100" }
            widgets:
              - { type: value, at: [0, 0], size: [100, 40], source: gpu.clock, hidden: true }
              - { type: value, at: [0, 0], size: [100, 40], source: gpu.power }
              - type: group
                at: [0, 0]
                size: [400, 400]
                hidden: true
                children:
                  - { type: value, at: [0, 0], size: [100, 40], source: "gpu.temp + cpu.temp" }
                  - { type: text, at: [0, 40], size: [100, 40], text: "{custom.build} {now|time:HH:mm}" }
                  - { type: graph, at: [0, 80], size: [200, 100], series: [{ source: gpu.load }] }
                  - { type: donut, at: [0, 180], size: [100, 100], slices: [{ source: ram.used }, { source: "100 - ram.used" }] }
            ring: { source: "cpu.load / 100" }
            """);
        File.WriteAllText(Path.Combine(_theme.Folder, "heat.sksl"),
            "uniform float heat; half4 main(float2 p) { return half4(heat, 0, 0, 1); }");
        using var loaded = ThemeWatcher.Load(_theme.Folder);
        var keys = ThemeKeys.Of(loaded.Spec);
        Assert.Equal(10, keys.Count);
        Assert.Equal(["custom.heat", "gpu.power"], ThemeKeys.Of(loaded.Spec, visibleOnly: true));
        using var engine = Engine();
        engine.Pause();
        Assert.True(engine.Start());
        Advance(30);
        Assert.Equal(new[] { Problem("custom.heat"), Problem("gpu.power") }, engine.MissingSensorProblems);
        Assert.Equal(2, Warnings.Length);
    }

    [Theory]
    [InlineData(RingMode.Theme, false, true, true)]
    [InlineData(RingMode.Off, false, true, false)]
    [InlineData(RingMode.Color, false, true, false)]
    [InlineData(RingMode.Theme, true, true, false)]
    [InlineData(RingMode.Theme, false, false, false)]
    public void Ring_keys_require_an_active_theme_ring_with_rules(RingMode mode, bool sink, bool rules, bool warns)
    {
        _theme.Write("canvas: { orientation: landscape }\nring:\n  source: cpu.load\n" +
            (rules ? "  when:\n    - above: 50\n      color: '#FF0000'\n" : ""));
        var settings = _settings with { Ring = mode, Sink = sink ? _dir.Path : null };
        using var engine = new MarqueeEngine(settings, _log, _services, _time);
        engine.Pause();
        Assert.True(engine.Start());
        Advance(30);
        Assert.Equal(warns ? 1 : 0, engine.MissingSensorProblems.Count);
        if (!warns) return;
        Assert.Equal(Problem("cpu.load"), Assert.Single(engine.MissingSensorProblems));
        Assert.True(engine.Apply(settings with { Ring = RingMode.Off }));
        Assert.Empty(engine.MissingSensorProblems);
        Assert.True(engine.Apply(settings));
        Advance(29);
        Assert.Empty(engine.MissingSensorProblems);
        Advance(1);
        Assert.Single(engine.MissingSensorProblems);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Idle_FPS_keys_do_not_warn_even_when_the_provider_is_disabled(bool enabled)
    {
        _theme.Write("""
            canvas: { orientation: landscape }
            widgets:
              - { type: text, at: [0, 0], size: [200, 40], text: "{fps} {frametime} {fps.app} {fps.1pct_low} {custom.build}" }
            """);
        using var engine = new MarqueeEngine(_settings with { GameFps = enabled }, _log, _services, _time);
        engine.Pause();
        Assert.True(engine.Start());
        Advance(60);
        Assert.Equal(Problem("custom.build"), Assert.Single(engine.MissingSensorProblems));
    }

    [Fact]
    public void Timer_observes_a_custom_reading_that_expires_between_evaluations()
    {
        using var engine = Engine();
        engine.Pause();
        Assert.True(engine.Start());
        Advance(30);
        Assert.Equal(2, engine.MissingSensorProblems.Count);
        _time.Advance(TimeSpan.FromSeconds(0.25));
        engine.Sensors.Set("custom.build", "ok", TimeSpan.FromSeconds(0.1));
        _time.Advance(TimeSpan.FromSeconds(0.75));
        Assert.Equal(Problem("gpu.temp"), Assert.Single(engine.MissingSensorProblems));
        Advance(29);
        Assert.Single(engine.MissingSensorProblems);
        Advance(1);
        Assert.Equal(2, engine.MissingSensorProblems.Count);
    }

    string Problem(string key, EngineSettings? settings = null)
    {
        var applied = settings ?? _settings;
        var warning = Strings.MissingSensor(key, SensorKeySources.Describe(key, applied), MissingSensorMonitor.Grace.TotalSeconds);
        return SensorKeySources.Context(key, applied, _services.DriverChanges) is { } context
            ? warning + " " + context : warning;
    }

    void Reload(MarqueeEngine engine, string layout)
    {
        var loaded = 0;
        void OnLoaded(LoadedThemeInfo _) => Interlocked.Increment(ref loaded);
        engine.ThemeLoaded += OnLoaded;
        try
        {
            _theme.Write(layout);
            Assert.True(Wait.Until(() => Volatile.Read(ref loaded) > 0), "The saved theme never reloaded.");
        }
        finally { engine.ThemeLoaded -= OnLoaded; }
    }
}
