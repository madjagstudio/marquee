using Marquee.Core.Expressions;
using Marquee.Core.Sensors;
using Marquee.Core.Tests.TestSupport;

namespace Marquee.Core.Tests;

public class FormattingTests
{
    [Fact]
    public void Documented_GHz_examples_scale_the_display_and_preserve_the_source_value()
    {
        var snapshot = TestSensors.Of(("gpu.clock", 2345));
        var value = Assert.IsType<SensorValue>(Expression.Parse("gpu.clock").Evaluate(snapshot));

        Assert.Equal(2345, value.Number);
        Assert.Equal("2.35 GHz", Formatting.Apply("{0:0,.00} GHz", value));
        Assert.Equal(new TemplateResult("2.35 GHz", false),
            Template.Parse("{(gpu.clock) / 1000:0.00} GHz").Render(snapshot));
        Assert.Equal(new TemplateResult("2.35 GHz", false),
            Template.Parse("{0:0,.00} GHz", withValue: true).Render(snapshot, value: value));
    }

    [Theory]
    [InlineData(0, "0s")]
    [InlineData(59.9, "59s")]
    [InlineData(60, "1m")]
    [InlineData(8040, "2h 14m")]
    [InlineData(3600, "1h 0m")]
    [InlineData(90061, "1d 1h")]
    [InlineData(-5, "0s")]
    public void Duration(double seconds, string expected) => Assert.Equal(expected, Formatting.Duration(seconds));

    [Theory]
    [InlineData(512, "512 B")]
    [InlineData(1536, "1.5 KB")]
    [InlineData(1073741824, "1.0 GB")]
    [InlineData(107374182400, "100 GB")]
    [InlineData(-1, "0 B")]
    public void Bytes(double bytes, string expected) => Assert.Equal(expected, Formatting.Bytes(bytes));

    [Fact]
    public void Helpers_show_missing_for_non_finite_numbers()
    {
        Assert.Equal(Formatting.Missing, Formatting.Duration(double.NaN));
        Assert.Equal(Formatting.Missing, Formatting.Duration(double.PositiveInfinity));
        Assert.Equal(Formatting.Missing, Formatting.Bytes(double.PositiveInfinity));
        Assert.Equal(Formatting.Missing, Formatting.Bytes(double.NaN));
    }

    [Theory]
    [InlineData(null, 72.456, "72.46")]
    [InlineData("{0:0.0}°C", 72.26, "72.3°C")]
    [InlineData("{0:0}%", 99.6, "100%")]
    [InlineData("bytes", 1536, "1.5 KB")]
    [InlineData("duration", 8040, "2h 14m")]
    public void Apply_formats_numbers(string? format, double value, string expected) =>
        Assert.Equal(expected, Formatting.Apply(format, SensorValue.Of(value)));

    [Theory]
    [InlineData(null)]
    [InlineData("{0:0.0}")]
    [InlineData("bytes")]
    public void Apply_shows_strings_as_they_are(string? format) =>
        Assert.Equal("idle", Formatting.Apply(format, SensorValue.Of("idle")));

    [Fact]
    public void Numbers_ignore_the_current_culture()
    {
        var previous = Thread.CurrentThread.CurrentCulture;
        Thread.CurrentThread.CurrentCulture = new System.Globalization.CultureInfo("de-DE");
        try
        {
            Assert.Equal("72.5°C", Formatting.Apply("{0:0.0}°C", SensorValue.Of(72.5)));
            Assert.Equal("1.5 KB", Formatting.Bytes(1536));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = previous;
        }
    }

    [Theory]
    [InlineData("{0:0.0}°C", true)]
    [InlineData("duration", true)]
    [InlineData("°C", false)]
    [InlineData("{0:0.0", false)]
    [InlineData("{1}", false)]
    public void FormatError_accepts_composite_formats_and_helpers(string format, bool valid) =>
        Assert.Equal(valid, Formatting.FormatError(format) is null);

    [Theory]
    [InlineData("0.0", null)]
    [InlineData("F15", null)]
    [InlineData("N015", null)]
    [InlineData("X", "Invalid number format 'X'")]
    [InlineData("F16", "number format 'F16' asks for too many digits (the limit is 15)")]
    [InlineData("F999999999", "number format 'F999999999' asks for too many digits (the limit is 15)")]
    [InlineData("00000000000000000000000000000000", null)]
    [InlineData("000000000000000000000000000000000", "number format '000000000000000000000000000000000' is too long (the limit is 32 characters)")]
    public void NumberFormatError_bounds_the_digits_a_format_can_ask_for(string format, string? error) =>
        Assert.Equal(error, Formatting.NumberFormatError(format));

    [Theory]
    [InlineData("{0:F99}", "number format 'F99' asks for too many digits (the limit is 15)")]
    [InlineData("{0,1000}", "format \"{0,1000}\" pads the value to 1000 characters (the limit is 100)")]
    [InlineData("{0,-1000:0.0}", "format \"{0,-1000:0.0}\" pads the value to 1000 characters (the limit is 100)")]
    [InlineData("{0,100:F15} and {0,-100}", null)]
    [InlineData("{{0:F99}} {0}", null)]
    public void FormatError_bounds_every_item(string format, string? error) =>
        Assert.Equal(error, Formatting.FormatError(format));
}
