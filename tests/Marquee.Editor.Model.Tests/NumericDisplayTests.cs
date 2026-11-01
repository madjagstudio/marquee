using System.Globalization;
using Marquee.Core.Expressions;
using Marquee.Core.Sensors;

namespace Marquee.Editor.Model.Tests;

public class NumericDisplayTests
{
    [Theory]
    [InlineData("{0:0}%")]
    [InlineData("{0:0}°")]
    [InlineData("{0:0}°C")]
    [InlineData("{0:0} GHz")]
    [InlineData("{0:0}{{unit}}")]
    [InlineData("{0:0} {{unit}}")]
    public void Attached_and_spaced_suffixes_round_trip(string format)
    {
        var settings = NumericDisplay.ReadFormat(format);
        Assert.NotNull(settings);
        Assert.Equal(format, NumericDisplay.WriteFormat(settings));
    }

    [Fact]
    public void Bundled_and_example_formats_are_recognized_when_simple_and_round_trip()
    {
        var files = Directory.GetFiles(Path.Combine(AppContext.BaseDirectory, "BundledFormats"), "*.yaml", SearchOption.AllDirectories);
        Assert.NotEmpty(files);
        var count = 0;
        foreach (var file in files)
        {
            var yaml = new YamlDotNet.RepresentationModel.YamlStream();
            yaml.Load(new StringReader(File.ReadAllText(file)));
            foreach (var format in Formats(yaml.Documents[0].RootNode))
            {
                count++;
                var simple = System.Text.RegularExpressions.Regex.IsMatch(format, @"^\{0:0,?(?:\.0{1,3}|\.##)?\}[^{}]*$");
                var settings = NumericDisplay.ReadFormat(format);
                if (simple)
                {
                    Assert.True(settings is not null, $"{file}: {format}");
                    Assert.Equal(format, NumericDisplay.WriteFormat(settings));
                }
                else Assert.Null(settings);
            }
        }
        Assert.True(count > 40);
    }

    static IEnumerable<string> Formats(YamlDotNet.RepresentationModel.YamlNode node)
    {
        if (node is YamlDotNet.RepresentationModel.YamlMappingNode map)
            foreach (var pair in map.Children)
            {
                if (pair.Key is YamlDotNet.RepresentationModel.YamlScalarNode { Value: "format" or "labels" }
                    && pair.Value is YamlDotNet.RepresentationModel.YamlScalarNode { Value: { } value }) yield return value;
                foreach (var nested in Formats(pair.Value)) yield return nested;
            }
        if (node is YamlDotNet.RepresentationModel.YamlSequenceNode list)
            foreach (var child in list.Children)
                foreach (var nested in Formats(child)) yield return nested;
    }

    [Fact]
    public void Two_decimal_gigahertz_uses_existing_rendering()
    {
        var settings = new DisplayFormat(2, "GHz", DisplayScale.DivideBy1000);
        var format = NumericDisplay.WriteFormat(settings);
        Assert.Equal("{0:0,.00} GHz", format);
        Assert.Equal(settings, NumericDisplay.ReadFormat(format));
        Assert.Equal("2.35 GHz", Formatting.Apply(format, SensorValue.Of(2345d)));
    }

    [Theory]
    [InlineData(0, "0,", "2")]
    [InlineData(1, "0,.0", "2.3")]
    [InlineData(2, "0,.00", "2.35")]
    [InlineData(3, "0,.000", "2.345")]
    [InlineData(null, "0,.##", "2.35")]
    public void Display_patterns_scale_without_changing_the_value(int? decimals, string pattern, string expected)
    {
        Assert.Equal(pattern, NumericDisplay.NumberPattern(decimals, divideBy1000: true));
        Assert.Equal(expected, Formatting.Format(SensorValue.Of(2345), pattern));
        var format = "{0:" + pattern + "} GHz";
        var settings = NumericDisplay.ReadFormat(format);
        Assert.Equal(new DisplayFormat(decimals, "GHz", DisplayScale.DivideBy1000), settings);
        Assert.Equal(format, NumericDisplay.WriteFormat(settings!));
        Assert.Equal(expected + " GHz", Formatting.Apply(format, SensorValue.Of(2345)));
    }

    [Theory]
    [InlineData(0, "0", "2345")]
    [InlineData(1, "0.0", "2345.0")]
    [InlineData(2, "0.00", "2345.00")]
    [InlineData(3, "0.000", "2345.000")]
    [InlineData(null, "0.##", "2345")]
    public void Unscaled_patterns_preserve_default_or_explicit_decimals(int? decimals, string pattern, string expected)
    {
        Assert.Equal(pattern, NumericDisplay.NumberPattern(decimals));
        var format = "{0:" + pattern + "}";
        var settings = NumericDisplay.ReadFormat(format);
        Assert.Equal(new DisplayFormat(decimals, ""), settings);
        Assert.Equal(format, NumericDisplay.WriteFormat(settings!));
        Assert.Equal(expected, Formatting.Apply(format, SensorValue.Of(2345)));
    }

    public static IEnumerable<object?[]> CanonicalFormats()
    {
        foreach (var (decimals, pattern) in new (int?, string)[] { (null, "0.##"), (0, "0"), (1, "0.0"), (2, "0.00"), (3, "0.000") })
        foreach (var scale in new[] { DisplayScale.None, DisplayScale.DivideBy1000 })
        foreach (var (suffix, escaped) in new[] { ("", ""), ("%", "%"), ("GHz", "GHz"), ("kW", "kW"), ("GB", "GB"),
            ("'unit' \"quoted\"", "'unit' \"quoted\""), ("{GHz}", "{{GHz}}"), ("{{0}} } {", "{{{{0}}}} }} {{"), (" GHz ", " GHz ") })
        {
            var number = scale == DisplayScale.None ? pattern : pattern.Insert(1, ",");
            yield return [decimals, scale, suffix, "{0:" + number + "}" + (escaped.Length == 0 ? "" : " " + escaped)];
        }
    }

    [Theory]
    [MemberData(nameof(CanonicalFormats))]
    public void Canonical_formats_round_trip_literal_suffixes(int? decimals, DisplayScale scale, string suffix, string format)
    {
        var settings = new DisplayFormat(decimals, suffix, scale);
        Assert.Equal(settings, NumericDisplay.ReadFormat(format));
        Assert.Equal(format, NumericDisplay.WriteFormat(settings));
        var number = Formatting.Format(SensorValue.Of(2345), NumericDisplay.NumberPattern(decimals, scale == DisplayScale.DivideBy1000));
        Assert.Equal(number + (suffix.Length == 0 ? "" : " " + suffix), Formatting.Apply(format, SensorValue.Of(2345)));
    }

    [Fact]
    public void Absent_format_is_descriptive_until_an_edit_is_applied()
    {
        string? format = null;
        var settings = NumericDisplay.ReadFormat(format);
        Assert.Equal(new DisplayFormat(null, ""), settings);
        Assert.Null(format);
        Assert.Equal("2.3", Formatting.Apply(format, SensorValue.Of(2.3)));
        Assert.Equal("{0:0.##} GHz", NumericDisplay.WriteFormat(settings! with { Suffix = "GHz" }));
    }

    [Theory]
    [InlineData("bytes")]
    [InlineData("duration")]
    [InlineData("time:HH:mm")]
    [InlineData("{0,8:0.00}")]
    [InlineData("{0:0,,.00}")]
    [InlineData("load {0:0}%")]
    [InlineData("{0} / {0}")]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("{0:0} ")]
    [InlineData("{0:0.0000}")]
    [InlineData("{0:F2}")]
    [InlineData("{0:0.#}")]
    [InlineData("{0:0.00")]
    [InlineData("{0:0} {1}")]
    [InlineData("{0:0} {0:0}")]
    [InlineData("{0:0} {")]
    [InlineData("{0:0} }")]
    [InlineData("{0:0} {{{GHz}}")]
    [InlineData("{0:0} {{GHz}}}")]
    [InlineData("{00:0}")]
    [InlineData(" {0:0}")]
    public void Noncanonical_or_malformed_formats_stay_custom(string format) => Assert.Null(NumericDisplay.ReadFormat(format));

    [Theory]
    [InlineData(-2345, "-2.35 GHz")]
    [InlineData(0, "0.00 GHz")]
    public void Scaled_formats_handle_negative_and_zero_readings(double value, string expected) =>
        Assert.Equal(expected, Formatting.Apply(NumericDisplay.WriteFormat(new DisplayFormat(2, "GHz", DisplayScale.DivideBy1000)), SensorValue.Of(value)));

    [Fact]
    public void Selecting_the_same_format_scale_writes_only_one_comma()
    {
        var settings = NumericDisplay.ReadFormat("{0:0.00} GHz")!;
        var scaled = NumericDisplay.WriteFormat(settings with { Scale = DisplayScale.DivideBy1000 });
        Assert.Equal("{0:0,.00} GHz", scaled);
        var reopened = NumericDisplay.ReadFormat(scaled)!;
        Assert.Equal(scaled, NumericDisplay.WriteFormat(reopened with { Scale = DisplayScale.DivideBy1000 }));
        Assert.Equal("{0:0.00} GHz", NumericDisplay.WriteFormat(reopened with { Scale = DisplayScale.None }));
    }

    [Theory]
    [InlineData(-1)]
    [InlineData(4)]
    public void Invalid_decimals_are_rejected(int decimals)
    {
        foreach (var scale in new[] { DisplayScale.None, DisplayScale.DivideBy1000 })
        {
            Assert.Throws<ArgumentOutOfRangeException>(() => NumericDisplay.NumberPattern(decimals, scale == DisplayScale.DivideBy1000));
            Assert.Throws<ArgumentOutOfRangeException>(() => NumericDisplay.WriteFormat(new DisplayFormat(decimals, "", scale)));
        }
    }

    [Fact]
    public void Selecting_the_same_scale_does_not_divide_again()
    {
        var source = NumericDisplay.ReadSource("gpu.clock");
        var scaled = NumericDisplay.WriteSource(source with { Scale = DisplayScale.DivideBy1000 });
        Assert.Equal("(gpu.clock) / 1000", scaled);
        Assert.Equal(scaled, NumericDisplay.WriteSource(NumericDisplay.ReadSource(scaled)
            with { Scale = DisplayScale.DivideBy1000 }));
        Assert.Equal("gpu.clock", NumericDisplay.WriteSource(NumericDisplay.ReadSource(scaled)
            with { Scale = DisplayScale.None }));
    }

    [Theory]
    [InlineData("(gpu.clock) / 1000", "gpu.clock")]
    [InlineData(" (gpu.clock + max(cpu.clock, 100))\t/\t1000 ", "gpu.clock + max(cpu.clock, 100)")]
    [InlineData("( gpu.clock ) / 1000", " gpu.clock ")]
    [InlineData("((gpu.clock) / 1000) / 1000", "(gpu.clock) / 1000")]
    [InlineData("(gpu.clock / 1000) / 1000", "gpu.clock / 1000")]
    [InlineData("((gpu.clock + cpu.clock)) / 1000", "(gpu.clock + cpu.clock)")]
    [InlineData("gpu.clock / 1000", "gpu.clock")]
    [InlineData(" gpu.clock\t/1000 ", "gpu.clock")]
    [InlineData("2345/1000", "2345")]
    [InlineData(" -2345.5 / 1000", "-2345.5")]
    [InlineData("0 / 1000", "0")]
    [InlineData("a * b / 1000", "a * b")]
    [InlineData("(a + b) * (c) / 1000", "(a + b) * (c)")]
    [InlineData("max(gpu.clock, 100) / 1000", "max(gpu.clock, 100)")]
    [InlineData("(gpu.clock / 1000)", "gpu.clock")]
    [InlineData("gpu.clock / 1000 / 1000", "gpu.clock / 1000")]
    public void Reads_only_one_recognized_outer_division(string text, string baseSource)
    {
        var source = NumericDisplay.ReadSource(text);
        Assert.Equal(new DisplaySource(baseSource, DisplayScale.DivideBy1000), source);
        Assert.Equal(baseSource, NumericDisplay.WriteSource(source with { Scale = DisplayScale.None }));
        Assert.Equal("(" + baseSource + ") / 1000", NumericDisplay.WriteSource(source));
    }

    [Theory]
    [InlineData(" gpu.clock ")]
    [InlineData("a + b / 1000")]
    [InlineData("(a) + (b) / 1000")]
    [InlineData("(gpu.clock) / 100")]
    [InlineData("(gpu.clock) / 1000.0")]
    [InlineData("(gpu.clock) / 01000")]
    [InlineData("(gpu.clock) / 1000 + 1")]
    public void Other_valid_expressions_remain_opaque_and_keep_their_spelling(string text)
    {
        var source = NumericDisplay.ReadSource(text);
        Assert.Equal(new DisplaySource(text, DisplayScale.None), source);
        Assert.Equal(text, NumericDisplay.WriteSource(source));
        var scaled = NumericDisplay.WriteSource(source with { Scale = DisplayScale.DivideBy1000 });
        Assert.Equal(text, NumericDisplay.ReadSource(scaled).BaseSource);
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    [InlineData("gpu.clock +")]
    [InlineData("(gpu.clock / 1000")]
    [InlineData("(gpu.clock)) / 1000")]
    [InlineData("unknown(gpu.clock)")]
    [InlineData("gpu.* / 1000")]
    public void Invalid_expressions_are_rejected_by_core(string text)
    {
        Assert.Throws<ExpressionException>(() => NumericDisplay.ReadSource(text));
        foreach (var scale in new[] { DisplayScale.None, DisplayScale.DivideBy1000 })
            Assert.Throws<ExpressionException>(() => NumericDisplay.WriteSource(new DisplaySource(text, scale)));
    }

    [Fact]
    public void Compound_source_keeps_precedence_through_save_and_reopen()
    {
        var snapshot = Snapshot();
        var source = NumericDisplay.ReadSource("gpu.clock + max(cpu.clock, 100)");
        var scaled = NumericDisplay.WriteSource(source with { Scale = DisplayScale.DivideBy1000 });
        Assert.Equal("(gpu.clock + max(cpu.clock, 100)) / 1000", scaled);
        Assert.Equal(2.5, Expression.Parse(scaled).Evaluate(snapshot)?.Number);
        var reopened = NumericDisplay.ReadSource(scaled);
        Assert.Equal(2500, Expression.Parse(NumericDisplay.WriteSource(reopened with { Scale = DisplayScale.None })).Evaluate(snapshot)?.Number);
        var text = TextTemplate.Write([new TemplatePart.Token(scaled, NumericDisplay.NumberPattern(2), TokenKind.Reading),
            new TemplatePart.Literal(" GHz")]);
        Assert.Equal(new TemplateResult("2.50 GHz", false), Template.Parse(text).Render(snapshot));
    }

    [Theory]
    [InlineData("missing.clock")]
    [InlineData("stale.clock")]
    public void Missing_or_stale_scaled_sources_still_evaluate_to_null(string key)
    {
        var source = NumericDisplay.WriteSource(NumericDisplay.ReadSource(key) with { Scale = DisplayScale.DivideBy1000 });
        Assert.Null(Expression.Parse(source).Evaluate(Snapshot()));
        Assert.Equal(new TemplateResult(Formatting.Missing, true), Template.Parse("{" + source + ":0.00}").Render(Snapshot()));
    }

    [Theory]
    [InlineData("bytes", 1536, "1.5 KB")]
    [InlineData("duration", 8040, "2h 14m")]
    [InlineData("time:HH:mm", 0, "00:00")]
    public void Reading_helpers_leaves_their_rendering_unchanged(string format, double value, string expected)
    {
        Assert.Null(NumericDisplay.ReadFormat(format));
        Assert.Equal(expected, Formatting.Apply(format, SensorValue.Of(value), new TimeLocale(TimeZoneInfo.Utc, CultureInfo.InvariantCulture)));
    }

    [Fact]
    public void Conversions_and_rendering_use_invariant_syntax()
    {
        var previous = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");
            var settings = new DisplayFormat(2, "GHz", DisplayScale.DivideBy1000);
            Assert.Equal("{0:0,.00} GHz", NumericDisplay.WriteFormat(settings));
            Assert.Equal(settings, NumericDisplay.ReadFormat("{0:0,.00} GHz"));
            Assert.Equal("2.35 GHz", Formatting.Apply(NumericDisplay.WriteFormat(settings), SensorValue.Of(2345)));
            var source = NumericDisplay.ReadSource("2345.5 / 1000");
            Assert.Equal(new DisplaySource("2345.5", DisplayScale.DivideBy1000), source);
            Assert.Equal("(2345.5) / 1000", NumericDisplay.WriteSource(source));
        }
        finally
        {
            CultureInfo.CurrentCulture = previous;
        }
    }

    static SensorSnapshot Snapshot()
    {
        var now = DateTimeOffset.UnixEpoch;
        return SensorSnapshot.Of(now, new Dictionary<string, SensorEntry>
        {
            ["gpu.clock"] = new(SensorValue.Of(2345), now, null, []),
            ["cpu.clock"] = new(SensorValue.Of(155), now, null, []),
            ["stale.clock"] = new(SensorValue.Of(2345), now.AddSeconds(-1), now, []),
        });
    }
}
