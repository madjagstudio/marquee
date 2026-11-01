using Marquee.Core.Expressions;
using Marquee.Core.Sensors;
using System.Globalization;

namespace Marquee.Editor.Model.Tests;

public class TextTemplateTests
{
    static TemplatePart.Token Token(string text) => Assert.IsType<TemplatePart.Token>(Assert.Single(TextTemplate.Parse(text)));

    [Theory]
    [InlineData("gpu.clock", false)]
    [InlineData("0", true)]
    public void Existing_comma_scale_is_preserved_by_decimals_and_removed_by_none(string key, bool ownValue)
    {
        var token = Token("{" + key + ":0,.00}");
        Assert.Equal(DisplayScale.DivideBy1000, TextTemplate.TokenScale(token, ownValue));
        Assert.Equal(token, TextTemplate.ChangeTokenScale(token, DisplayScale.DivideBy1000, ownValue));
        token = TextTemplate.ChangeTokenDecimals(token, 1, ownValue);
        Assert.Equal("{" + key + ":0,.0}", TextTemplate.Write([token]));
        token = TextTemplate.ChangeTokenScale(token, DisplayScale.None, ownValue);
        Assert.Equal("{" + key + ":0.0}", TextTemplate.Write([token]));
        token = TextTemplate.ChangeTokenScale(token, DisplayScale.DivideBy1000, ownValue);
        Assert.Equal(DisplayScale.DivideBy1000, TextTemplate.TokenScale(token, ownValue));
        Assert.False(token.Key.Contains("/ 1000") && token.Format!.Contains(','));
    }

    [Theory]
    [InlineData("{gpu.clock:0.00}", false, "{gpu.clock:0.##}")]
    [InlineData("{gpu.clock:0,.00}", false, "{gpu.clock:0,.##}")]
    [InlineData("{a * b / 1000:0.00}", false, "{a * b / 1000:0.##}")]
    [InlineData("{0:0,.00}", true, "{0:0,.##}")]
    public void Default_decimals_preserve_the_existing_scale(string text, bool ownValue, string expected) =>
        Assert.Equal(expected, TextTemplate.Write([TextTemplate.ChangeTokenDecimals(Token(text), null, ownValue)]));

    [Fact]
    public void A_handwritten_product_division_is_already_scaled()
    {
        var token = Token("{a * b / 1000:0.00}");
        Assert.True(TextTemplate.CanChangeTokenScale(token, false));
        Assert.Equal(DisplayScale.DivideBy1000, TextTemplate.TokenScale(token, false));
        Assert.Equal(token, TextTemplate.ChangeTokenScale(token, DisplayScale.DivideBy1000, false));
        Assert.Equal("{a * b:0.00}", TextTemplate.Write([TextTemplate.ChangeTokenScale(token, DisplayScale.None, false)]));
    }

    [Theory]
    [InlineData("{a + b / 1000}")]
    [InlineData("{max(a / 1000, b)}")]
    [InlineData("{a / 1000 / 1000}")]
    [InlineData("{a / 1000:0,.00}")]
    [InlineData("{a:0,,.00}")]
    public void Ambiguous_scaling_cannot_be_applied_twice(string text)
    {
        var token = Token(text);
        Assert.False(TextTemplate.CanChangeTokenScale(token, false));
        Assert.Equal(token, TextTemplate.ChangeTokenScale(token, DisplayScale.DivideBy1000, false));
        Assert.Equal(token, TextTemplate.ChangeTokenScale(token, DisplayScale.None, false));
    }

    [Fact]
    public void Scaling_one_reading_preserves_other_tokens_literals_and_lossless_spelling()
    {
        const string original = "{{Clock}} { gpu.clock :0.00} GHz / {cpu.temp:0.0} degrees";
        var parts = TextTemplate.Parse(original).ToList();
        var token = Assert.IsType<TemplatePart.Token>(parts[1]);
        parts[1] = TextTemplate.ChangeTokenScale(token, DisplayScale.DivideBy1000, false);
        const string scaled = "{{Clock}} { (gpu.clock) / 1000 :0.00} GHz / {cpu.temp:0.0} degrees";
        Assert.Equal(scaled, TextTemplate.Write(parts));
        parts = TextTemplate.Parse(TextTemplate.Write(parts)).ToList();
        token = Assert.IsType<TemplatePart.Token>(parts[1]);
        Assert.Equal(DisplayScale.DivideBy1000, TextTemplate.TokenScale(token, false));
        Assert.Equal(token, TextTemplate.ChangeTokenScale(token, DisplayScale.DivideBy1000, false));
        parts[1] = TextTemplate.ChangeTokenDecimals(token, 3, false);
        Assert.Equal(scaled.Replace(":0.00}", ":0.000}"), TextTemplate.Write(parts));
        parts[1] = TextTemplate.ChangeTokenScale((TemplatePart.Token)parts[1], DisplayScale.None, false);
        Assert.Equal(original.Replace(":0.00}", ":0.000}"), TextTemplate.Write(parts));
    }

    [Theory]
    [InlineData("gpu.clock + 1000")]
    [InlineData("gpu.clock * 2 - 2345")]
    public void Compound_expressions_scale_the_whole_reading_and_keep_custom_formats(string source)
    {
        var token = Token("{" + source + ":000.0000}");
        var scaled = TextTemplate.ChangeTokenScale(token, DisplayScale.DivideBy1000, false);
        Assert.Equal("(" + source + ") / 1000", scaled.Key);
        Assert.Equal(token.Format, scaled.Format);
        var snapshot = SensorSnapshot.Of(DateTimeOffset.UtcNow, new Dictionary<string, SensorEntry>
        { ["gpu.clock"] = new(SensorValue.Of(2345), DateTimeOffset.UtcNow, null, []) });
        Assert.Equal(source.Contains('+') ? "003.3450" : "002.3450",
            Template.Parse(TextTemplate.Write([scaled])).Render(snapshot).Text);
        Assert.Equal(token, TextTemplate.ChangeTokenScale(scaled, DisplayScale.None, false));
    }

    [Theory]
    [InlineData(null, "0,.##")]
    [InlineData("0.##", "0,.##")]
    [InlineData("0", "0,")]
    [InlineData("0.0", "0,.0")]
    [InlineData("0.00", "0,.00")]
    [InlineData("0.000", "0,.000")]
    public void Own_value_scaling_preserves_zero_and_survives_reparse(string? pattern, string scaledPattern)
    {
        var token = Token("{0" + (pattern is null ? "" : ":" + pattern) + "}");
        var scaled = TextTemplate.ChangeTokenScale(token, DisplayScale.DivideBy1000, true);
        Assert.Equal("0", scaled.Key);
        Assert.Equal(scaledPattern, scaled.Format);
        scaled = Token(TextTemplate.Write([scaled]));
        Assert.Equal(DisplayScale.DivideBy1000, TextTemplate.TokenScale(scaled, true));
        Assert.Equal(scaled, TextTemplate.ChangeTokenScale(scaled, DisplayScale.DivideBy1000, true));
        var edited = TextTemplate.ChangeTokenDecimals(scaled, 3, true);
        Assert.Equal("{0:0,.000}", TextTemplate.Write([edited]));
        Assert.Equal("{0:0.000}", TextTemplate.Write([TextTemplate.ChangeTokenScale(edited, DisplayScale.None, true)]));
    }

    [Theory]
    [InlineData("N2")]
    [InlineData("#,##0.00")]
    [InlineData("0,,.00")]
    public void Custom_own_value_requires_an_explicit_decimal_choice_before_scaling(string format)
    {
        var token = Token("{0:" + format + "}");
        Assert.False(TextTemplate.CanChangeTokenScale(token, true));
        Assert.Equal(token, TextTemplate.ChangeTokenScale(token, DisplayScale.DivideBy1000, true));
        Assert.Equal(token, TextTemplate.ChangeTokenScale(token, DisplayScale.None, true));
        var edited = TextTemplate.ChangeTokenDecimals(token, 2, true);
        Assert.True(TextTemplate.CanChangeTokenScale(edited, true));
        Assert.Equal("{0:0,.00}", TextTemplate.Write([TextTemplate.ChangeTokenScale(edited, DisplayScale.DivideBy1000, true)]));
    }

    [Fact]
    public void Ordinary_zero_uses_expression_scaling()
    {
        var token = TextTemplate.ChangeTokenScale(Token("{0}"), DisplayScale.DivideBy1000, false);
        Assert.Equal("{(0) / 1000}", TextTemplate.Write([token]));
        Assert.Equal("{(0) / 1000:0.000}", TextTemplate.Write([TextTemplate.ChangeTokenDecimals(token, 3, false)]));
        Assert.Equal("0", Template.Parse(TextTemplate.Write([token])).Render(
            SensorSnapshot.Of(DateTimeOffset.UtcNow, new Dictionary<string, SensorEntry>())).Text);
    }

    [Theory]
    [InlineData("{gpu.vram_used | bytes}")]
    [InlineData("{0|duration}")]
    [InlineData("{now|time:HH:mm}")]
    [InlineData("{now|date:D}")]
    public void Helpers_and_clocks_refuse_numeric_edits(string text)
    {
        var token = Token(text);
        Assert.False(TextTemplate.CanChangeTokenDecimals(token));
        foreach (var ownValue in new[] { false, true })
        {
            Assert.False(TextTemplate.CanChangeTokenScale(token, ownValue));
            Assert.Equal(token, TextTemplate.ChangeTokenScale(token, DisplayScale.DivideBy1000, ownValue));
            Assert.Equal(token, TextTemplate.ChangeTokenDecimals(token, 3, ownValue));
        }
        Assert.Equal(text, TextTemplate.Write([token]));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" plain words ")]
    [InlineData("CPU {cpu.temp} / {gpu.temp:0.00}")]
    [InlineData("{now|time:h:mm:ss tt} {now|date:dddd, MMMM d, yyyy}")]
    [InlineData("{{CPU}} {{{cpu.temp:0}}}")]
    [InlineData("{ cpu.temp :0.0} {gpu.vram_used|bytes} {cpu.load + 2:0}")]
    [InlineData("{now | time: 'at' HH:mm }")]
    public void Syntax_round_trips_exactly(string text) => Assert.Equal(text, TextTemplate.Write(TextTemplate.Parse(text)));

    [Fact]
    public void Tokens_have_their_reading_and_format()
    {
        var parts = TextTemplate.Parse("CPU {cpu.temp:0} {now|time:HH:mm} {now|date:D}");
        Assert.Equal("CPU ", Assert.IsType<TemplatePart.Literal>(parts[0]).Text);
        var tokens = parts.OfType<TemplatePart.Token>().ToList();
        Assert.Equal(("cpu.temp", "0", TokenKind.Reading), (tokens[0].Key, tokens[0].Format, tokens[0].Kind));
        Assert.Equal(TokenKind.Time, tokens[1].Kind);
        Assert.Equal(TokenKind.Date, tokens[2].Kind);
    }

    [Theory]
    [InlineData("{cpu.temp")]
    [InlineData("{cpu.temp|unknown}")]
    [InlineData("{now|date:}")]
    public void Invalid_syntax_is_rejected_by_core(string text) => Assert.Throws<ExpressionException>(() => TextTemplate.Parse(text));

    [Fact]
    public void Changing_clock_format_preserves_other_parts_and_spelling()
    {
        const string text = "{now | time:h:mm tt} {now|date:dddd}";
        Assert.Equal("{now | time:HH:mm} {now|date:dddd}", TextTemplate.ChangeFormat(text, TokenKind.Time, TextTemplate.Pattern(TimeFormat.Hour24)));
    }

    [Fact]
    public void Date_choices_render_through_core()
    {
        var snapshot = SensorSnapshot.Of(new DateTimeOffset(2026, 10, 22, 17, 30, 45, TimeSpan.Zero), new Dictionary<string, SensorEntry>());
        var locale = new TimeLocale(TimeZoneInfo.Utc, CultureInfo.GetCultureInfo("en-US"));
        var expected = new[] { "Thursday, October 22, 2026", "10/22/2026", "October 22", "Thursday" };
        foreach (var format in Enum.GetValues<DateFormat>())
        {
            var text = TextTemplate.Write([new TemplatePart.Token("now", TextTemplate.Pattern(format), TokenKind.Date)]);
            var rendered = Template.Parse(text).Render(snapshot, locale);
            Assert.False(rendered.Stale);
            Assert.Equal(expected[(int)format], rendered.Text);
        }
    }

    [Theory]
    [InlineData("f", "D")]
    [InlineData("F", "D")]
    [InlineData("g", "d")]
    [InlineData("G", "d")]
    public void Changing_a_combined_clock_time_keeps_its_date(string pattern, string date)
    {
        var text = "Before {now|time:" + pattern + "} after";
        Assert.Equal(text, TextTemplate.Write(TextTemplate.Parse(text)));
        Assert.Equal("Before {now|date:" + date + "} {now|time:HH:mm} after",
            TextTemplate.ChangeFormat(text, TokenKind.Time, "HH:mm"));
    }

    [Theory]
    [InlineData("f", "t")]
    [InlineData("F", "T")]
    [InlineData("g", "t")]
    [InlineData("G", "T")]
    public void Changing_a_combined_date_keeps_its_time(string pattern, string time) =>
        Assert.Equal("{now|date:dddd} {now|time:" + time + "}",
            TextTemplate.ChangeFormat("{now|date:" + pattern + "}", TokenKind.Date, "dddd"));

    [Theory]
    [InlineData("{now|time:dddd}", "{now|date:D}")]
    [InlineData("{ now | time:dddd}", "{ now | date:D}")]
    public void Editing_a_legacy_date_uses_the_date_helper(string text, string expected)
    {
        Assert.Equal(text, TextTemplate.Write(TextTemplate.Parse(text)));
        Assert.Equal(expected, TextTemplate.ChangeFormat(text, TokenKind.Date, "D"));
    }

    [Theory]
    [InlineData("{now|time:HH:mm}", true)]
    [InlineData("{now|time:HH:mm} {now|date:D}", true)]
    [InlineData("{now|time:dddd}", true)]
    [InlineData("Time {now|time:HH:mm}", false)]
    [InlineData("{cpu.temp:0}", false)]
    [InlineData(" ", false)]
    public void Only_clock_tokens_make_a_clock(string text, bool expected) => Assert.Equal(expected, TextTemplate.IsClock(text));

    [Theory]
    [InlineData("dddd, MMMM d, yyyy")]
    [InlineData("dd MMM yyyy")]
    [InlineData("'Today is' dddd")]
    public void Existing_date_patterns_get_date_choices(string pattern) =>
        Assert.Equal(TokenKind.Date, Assert.IsType<TemplatePart.Token>(Assert.Single(TextTemplate.Parse("{now|time:" + pattern + "}"))).Kind);

    [Theory]
    [InlineData(TimeFormat.Hour12, "h:mm tt")]
    [InlineData(TimeFormat.Hour12Seconds, "h:mm:ss tt")]
    [InlineData(TimeFormat.Hour24, "HH:mm")]
    [InlineData(TimeFormat.Hour24Seconds, "HH:mm:ss")]
    public void Time_choices_write_the_requested_patterns(TimeFormat choice, string expected) => Assert.Equal(expected, TextTemplate.Pattern(choice));
}
