namespace Marquee.Host.Tests;

public class SensorKeySourcesTests
{
    static readonly EngineSettings Settings = new() { ThemeFolder = "theme" };

    [Theory]
    [InlineData("lhm")]
    [InlineData("hwinfo")]
    [InlineData("none")]
    public void Context_names_all_changed_GPUs_only_for_enabled_GPU_keys(string source)
    {
        var settings = Settings with { Sensors = source };
        GpuDriverChange[] changes = [new("Radeon", "31.0", "32.0"), new("Intel", "10.0", "11.0")];
        var context = SensorKeySources.Context("gpu.temp", settings, changes);
        if (source == "none") Assert.Null(context);
        else
        {
            Assert.Contains("Radeon: 31.0 -> 32.0; Intel: 10.0 -> 11.0", context);
            Assert.Contains("it may be the cause", context);
            Assert.Contains("Shared Memory Support", context);
            Assert.DoesNotContain("gpu.temp", context);
            Assert.Equal(source == "lhm", context!.Contains("fallback", StringComparison.Ordinal));
            Assert.DoesNotContain("driver", SensorKeySources.Context("gpu.temp", settings, []));
        }

        foreach (var key in new[] { "cpu.temp", "ram.used", "fan.case", "custom.gpu", "fps", "claude.context.pct", "GPU.temp" })
        {
            var other = SensorKeySources.Context(key, settings, changes);
            Assert.DoesNotContain("driver", other ?? "");
            var hardware = key.StartsWith("cpu.", StringComparison.Ordinal) || key.StartsWith("ram.", StringComparison.Ordinal)
                || key.StartsWith("fan.", StringComparison.Ordinal);
            if (hardware && source != "none") Assert.Contains("Shared Memory Support", other);
            else Assert.Null(other);
        }
    }

    [Theory]
    [InlineData("lhm", "lhm (LibreHardwareMonitor, with HWiNFO fallback)")]
    [InlineData("hwinfo", "hwinfo (HWiNFO)")]
    [InlineData("none", "none (hardware sensors disabled)")]
    public void All_hardware_families_use_the_selected_source(string source, string expected)
    {
        foreach (var key in new[] { "cpu.temp", "cpu.clock", "cpu.voltage", "gpu.temp", "gpu.hotspot", "gpu.power",
                     "gpu.vram_used", "gpu.fan", "ram.total", "ram.used_pct", "fan.cpu_fan", "gpu.unseen" })
            Assert.Equal(expected, SensorKeySources.Describe(key, Settings with { Sensors = source }));
    }

    [Theory]
    [InlineData("fps")]
    [InlineData("fps.app")]
    [InlineData("fps.1pct_low")]
    [InlineData("frametime")]
    public void Frame_keys_name_PresentMon_and_its_enabled_state(string key)
    {
        Assert.False(SensorKeySources.ExpectedWhenIdle(key));
        Assert.Equal("PresentMon", SensorKeySources.Describe(key, Settings));
        Assert.Equal("PresentMon (disabled)", SensorKeySources.Describe(key, Settings with { GameFps = false }));
    }

    [Theory]
    [InlineData("gpu.clock")]
    [InlineData("custom.fps")]
    [InlineData("FPS")]
    [InlineData("fps_counter")]
    [InlineData("frametime.extra")]
    public void Idle_exemption_is_limited_to_the_case_sensitive_FPS_family(string key) =>
        Assert.True(SensorKeySources.ExpectedWhenIdle(key));

    [Theory]
    [InlineData("claude.sessions.total")]
    [InlineData("claude.sessions.busy")]
    [InlineData("claude.sessions.idle")]
    public void Claude_sessions_are_separate_from_usage_and_bridge(string key)
    {
        Assert.Equal("Claude Code session files", SensorKeySources.Describe(key, Settings with { ClaudeUsage = false }));
        Assert.Equal("Claude Code session files (disabled)", SensorKeySources.Describe(key, Settings with { ClaudeSessions = false }));
    }

    [Theory]
    [InlineData("claude.five_hour.pct")]
    [InlineData("claude.five_hour.resets_at")]
    [InlineData("claude.seven_day.pct")]
    [InlineData("claude.seven_day.resets_at")]
    [InlineData("claude.updated_at")]
    public void Shared_Claude_keys_name_possible_writers_without_claiming_provenance(string key)
    {
        Assert.Equal("Claude Code status-line bridge or usage poll", SensorKeySources.Describe(key, Settings));
        Assert.Equal("Claude Code status-line bridge (usage poll disabled)",
            SensorKeySources.Describe(key, Settings with { ClaudeUsage = false, ClaudeSessions = false }));
    }

    [Theory]
    [InlineData("claude.seven_day_model.pct")]
    [InlineData("claude.seven_day_model.resets_at")]
    [InlineData("claude.seven_day_model.name")]
    public void Model_limits_are_only_supplied_by_the_usage_poll(string key)
    {
        Assert.Equal("Claude Code usage poll", SensorKeySources.Describe(key, Settings));
        Assert.Equal("Claude Code usage poll (disabled)", SensorKeySources.Describe(key, Settings with { ClaudeUsage = false }));
    }

    [Theory]
    [InlineData("claude.context.pct")]
    [InlineData("claude.other")]
    [InlineData("claude.five_hour.other")]
    [InlineData("claude.FIVE_HOUR.pct")]
    public void Other_Claude_keys_do_not_claim_usage_can_supply_them(string key)
    {
        Assert.Equal("Claude Code status-line bridge", SensorKeySources.Describe(key, Settings));
        Assert.Equal("Claude Code status-line bridge", SensorKeySources.Describe(key, Settings with { ClaudeUsage = false }));
    }

    [Theory]
    [InlineData("codex.primary.pct")]
    [InlineData("codex.secondary.resets_at")]
    [InlineData("codex.sessions.total")]
    [InlineData("codex.updated_at")]
    public void Codex_keys_use_logs(string key)
    {
        Assert.Equal("Codex logs", SensorKeySources.Describe(key, Settings));
        Assert.Equal("Codex logs (disabled)", SensorKeySources.Describe(key, Settings with { Codex = false }));
    }

    [Fact]
    public void Custom_keys_use_HTTP_even_when_never_seen()
    {
        Assert.Equal("Custom values HTTP input", SensorKeySources.Describe("custom.unseen", Settings));
        Assert.Equal("Custom values HTTP input (disabled)", SensorKeySources.Describe("custom.unseen", Settings with { HttpPort = null }));
    }

    [Theory]
    [InlineData("unknown")]
    [InlineData("now")]
    [InlineData("GPU.temp")]
    [InlineData("FPS")]
    [InlineData("Claude.context.pct")]
    [InlineData("CODEX.primary.pct")]
    [InlineData("Custom.value")]
    [InlineData("cpu")]
    [InlineData("gpuish.temp")]
    [InlineData("fpsish")]
    [InlineData("frametime.other")]
    [InlineData("voltage.core")]
    public void Unknown_and_case_mismatched_families_are_unknown(string key) =>
        Assert.Equal("unknown source", SensorKeySources.Describe(key, Settings));
}
