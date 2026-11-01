using System.Globalization;
using System.Windows;
using Marquee.Core.Themes.Validation;
using Marquee.Editor.Resources;

namespace Marquee.Editor.Dialogs;

/// Every issue, in validator order, without shortening or rewriting library diagnostic messages.
public partial class ThemeReportDialog : Window
{
    public sealed record Row(string Severity, string File, string Line, string Message);
    public IReadOnlyList<Row> Rows { get; }

    public ThemeReportDialog(ThemeReport report)
    {
        Rows = report.Issues.Select(issue => new Row(
            issue.Severity == IssueSeverity.Error ? Strings.ThemeReportError : Strings.ThemeReportWarning,
            issue.File, issue.Line > 0 ? issue.Line.ToString(CultureInfo.CurrentCulture) : "", issue.Message)).ToArray();
        DataContext = this;
        InitializeComponent();
        Summary.Text = Strings.ThemeReportSummary(report.Name, report.Errors, report.Warnings);
    }

    void OnClose(object sender, RoutedEventArgs e) => Close();
}
