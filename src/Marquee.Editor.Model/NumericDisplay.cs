using System.Text;
using Marquee.Core.Expressions;

namespace Marquee.Editor.Model;

public enum DisplayScale { None, DivideBy1000 }
public sealed record DisplaySource(string BaseSource, DisplayScale Scale);

/// Null decimals retain the default of up to two places. Suffix is literal text; its separator is stored separately.
public sealed record DisplayFormat(int? Decimals, string Suffix, DisplayScale Scale = DisplayScale.None, bool SpaceBeforeSuffix = true);

/// Editor choices expressed in existing Core syntax. Reading is descriptive: callers retain the original text
/// (including an absent format) until an edit is applied. Unrecognized formats remain custom.
public static class NumericDisplay
{
    /// Recognize one division of the whole expression, preserving the operand's spelling.
    public static DisplaySource ReadSource(string source)
    {
        Expression.Parse(source);
        var text = source.Trim();
        while (HasOuterParentheses(text)) text = text[1..^1].Trim();
        var division = text.LastIndexOf('/');
        if (division >= 0 && text[(division + 1)..].Trim() == "1000")
        {
            var operand = text[..division].Trim();
            // Addition and subtraction bind less tightly than division. A trailing divisor in
            // a sum belongs only to its final term, not to the whole chip.
            var depth = 0;
            var previous = '\0';
            var additive = false;
            foreach (var c in operand)
            {
                if (char.IsWhiteSpace(c)) continue;
                if (c == '(') depth++;
                else if (c == ')') depth--;
                else if (depth == 0 && (c is '+' or '-') && previous != '\0' && !"+-*/%".Contains(previous)) additive = true;
                previous = c;
            }
            if (depth == 0 && !additive)
                return new DisplaySource(HasOuterParentheses(operand) ? operand[1..^1] : operand, DisplayScale.DivideBy1000);
        }
        return new DisplaySource(source, DisplayScale.None);
    }

    /// Unrecognized or additional divisions require editing the expression explicitly.
    public static bool CanChangeSourceScale(string source) => !ReadSource(source).BaseSource.Contains('/');

    // The first opening parenthesis must close at the end of the operand, not midway through a compound expression.
    static bool HasOuterParentheses(string text)
    {
        if (!text.StartsWith('(')) return false;
        var depth = 0;
        for (var i = 0; i < text.Length; i++)
        {
            if (text[i] == '(') depth++;
            else if (text[i] == ')' && --depth == 0) return i == text.Length - 1;
        }
        return false;
    }

    /// Supply the BaseSource returned by ReadSource, not an already-scaled expression;
    /// the selected Scale is applied to that base exactly once.
    public static string WriteSource(DisplaySource source)
    {
        Expression.Parse(source.BaseSource);
        return source.Scale switch
        {
            DisplayScale.None => source.BaseSource,
            DisplayScale.DivideBy1000 => "(" + source.BaseSource + ") / 1000",
            _ => throw new ArgumentOutOfRangeException(nameof(source)),
        };
    }

    public static string NumberPattern(int? decimals, bool divideBy1000 = false)
    {
        if (decimals is < 0 or > 3)
            throw new ArgumentOutOfRangeException(nameof(decimals));
        var fraction = decimals is null ? ".##"
            : decimals == 0 ? "" : "." + new string('0', decimals.Value);
        return "0" + (divideBy1000 ? "," : "") + fraction;
    }

    /// Accept only canonical spellings that WriteFormat can reconstruct exactly. Null describes the existing
    /// default; it does not request a write. A null result means the format must remain custom until explicitly edited.
    public static DisplayFormat? ReadFormat(string? format)
    {
        if (format is null) return new DisplayFormat(null, "");
        if (!format.StartsWith("{0:", StringComparison.Ordinal)) return null;
        var close = format.IndexOf('}');
        if (close < 0) return null;
        var settings = format[3..close] switch
        {
            "0" => new DisplayFormat(0, ""),
            "0.0" => new DisplayFormat(1, ""),
            "0.00" => new DisplayFormat(2, ""),
            "0.000" => new DisplayFormat(3, ""),
            "0.##" => new DisplayFormat(null, ""),
            "0," => new DisplayFormat(0, "", DisplayScale.DivideBy1000),
            "0,.0" => new DisplayFormat(1, "", DisplayScale.DivideBy1000),
            "0,.00" => new DisplayFormat(2, "", DisplayScale.DivideBy1000),
            "0,.000" => new DisplayFormat(3, "", DisplayScale.DivideBy1000),
            "0,.##" => new DisplayFormat(null, "", DisplayScale.DivideBy1000),
            _ => null,
        };
        if (settings is null || close == format.Length - 1) return settings;
        // A separator with no suffix would be lost on write, so keep that spelling custom too.
        var spaced = format[close + 1] == ' ';
        var start = close + (spaced ? 2 : 1);
        if (start == format.Length) return null;
        var suffix = new StringBuilder();
        for (var i = start; i < format.Length; i++)
        {
            var c = format[i];
            if (c is '{' or '}')
            {
                if (i + 1 == format.Length || format[i + 1] != c) return null;
                i++;
            }
            suffix.Append(c);
        }
        return settings with { Suffix = suffix.ToString(), SpaceBeforeSuffix = spaced };
    }

    public static string WriteFormat(DisplayFormat format)
    {
        var suffix = format.Suffix.Replace("{", "{{").Replace("}", "}}");
        return "{0:" + NumberPattern(format.Decimals, format.Scale == DisplayScale.DivideBy1000) + "}"
            + (suffix.Length == 0 ? "" : (format.SpaceBeforeSuffix ? " " : "") + suffix);
    }
}
