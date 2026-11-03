using Marquee.Core.Sensors;
using Marquee.Host.Tests.TestSupport;

namespace Marquee.Host.Tests;

public class SensorSourcesTests
{
    [Theory]
    [InlineData("lhm")]
    [InlineData("hwinfo")]
    [InlineData("none")]
    [InlineData("unknown")]
    public void Only_lhm_composes_two_sources(string mode)
    {
        var primary = new FallbackHardwareProviderTests.FakeProvider();
        var fallback = new FallbackHardwareProviderTests.FakeProvider();
        var calls = new List<string>();
        ISensorProvider? Build(string name)
        {
            calls.Add(name);
            return name switch { "lhm" => primary, "hwinfo" => fallback, _ => null };
        }

        using var source = SensorSources.Create(mode, new ListLog(), Build);
        if (mode == "lhm")
        {
            Assert.IsType<FallbackHardwareProvider>(source);
            Assert.Equal(new[] { "lhm", "hwinfo" }, calls);
            source.Poll(new SensorStore());
            Assert.Equal(1, primary.PollCount);
            Assert.Equal(1, fallback.PollCount);
        }
        else
        {
            Assert.Equal(new[] { mode }, calls);
            if (mode == "hwinfo") Assert.Same(fallback, source);
            else Assert.Null(source);
        }
    }
}
