using Marquee.Editor.Resources;
using System.Globalization;
using System.Resources;
using Marquee.Core.Themes.Validation;
using Marquee.Editor.Dialogs;
using Marquee.Editor.Model;
using Marquee.Editor.Session;
using Marquee.Editor.Tests.TestSupport;

namespace Marquee.Editor.Tests;

/// The editor's text comes from Strings.resx, through a Strings member of the same name for each entry.
public class StringsTests
{
    [Fact]
    public void Sharing_labels_and_every_failure_wrapper_follow_swapped_resources() => Sta.Run(() =>
    {
        var original = Strings.ResourceManager;
        try
        {
            Strings.ResourceManager = new SharingResources(original);
            using var environment = new TestEnvironment();
            using var editor = new OpenEditor(environment, environment.AddTheme("mine"));
            Assert.Contains(editor.Model.ThemeActions(), choice => choice.Label == "translated ExportThemeMenu");
            Assert.Equal("translated ThemeExportSaveTitle", Strings.ThemeExportSaveTitle);
            Assert.Equal("translated ThemeZipFiles", Strings.ThemeZipFiles);
            Assert.Equal("translated StartImport", Strings.StartImport);
            Assert.Equal("translated StartImportTip", Strings.StartImportTip);
            Assert.Equal("translated ImportBusy", Strings.ImportBusy);
            Assert.Equal("translated ThemeImportNameBlocked :: path", ThemeSharingMessages.ImportNameBlocked("path"));
            Assert.Equal("backup path", ThemeSharingMessages.RetainedBackup("path"));
            var conflict = new ThemeImportConflictDialog("mine", true, _ => null);
            Assert.Equal("translated ThemeImportTitle", conflict.Title);
            Assert.Equal("translated ThemeImportRename", ((System.Windows.Controls.Button)conflict.FindName("RenameButton")).Content);
            Assert.Equal("translated ThemeImportReplace", ((System.Windows.Controls.Button)conflict.FindName("ReplaceButton")).Content);
            conflict.Close();
            foreach (var failure in Enum.GetValues<ThemeSharingFailure>())
            {
                var text = ThemeSharingMessages.Describe(new ThemeSharingException(failure, "original OS detail"));
                Assert.Equal($"translated ThemeSharing{failure} :: original OS detail", text);
            }
            var dialog = new ThemeReportDialog(new ThemeReport("mine", null,
                [new ThemeIssue(IssueSeverity.Error, "layout.yaml", 2, "original diagnostic")]));
            Assert.Equal("translated ThemeReportTitle", dialog.Title);
            Assert.Equal("translated ThemeReportError", dialog.Rows[0].Severity);
            Assert.Equal("original diagnostic", dialog.Rows[0].Message);
            dialog.Close();
        }
        finally { Strings.ResourceManager = original; }
    });

    sealed class SharingResources(ResourceManager original) : ResourceManager
    {
        public override string? GetString(string name, CultureInfo? culture) => name switch
        {
            "ThemeSharingWithDetail" => "{0} :: {1}",
            "ThemeReportSummary" => "{0} / {1} / {2}",
            "ThemeExportSucceeded" => "translated {0}",
            "ThemeImportRetainedBackup" => "backup {0}",
            "ThemeImportConflict" => "conflict {0}",
            _ when name.StartsWith("ThemeSharing", StringComparison.Ordinal)
                || name.StartsWith("ThemeReport", StringComparison.Ordinal)
                || name.StartsWith("ThemeExport", StringComparison.Ordinal)
                || name.StartsWith("ExportTheme", StringComparison.Ordinal)
                || name.StartsWith("ThemeImport", StringComparison.Ordinal)
                || name.StartsWith("StartImport", StringComparison.Ordinal)
                || name is "ThemeZipFiles" or "ImportBusy" => "translated " + name,
            _ => original.GetString(name, culture),
        };
    }

    [Fact]
    public void Colour_opacity_labels_come_from_resources()
    {
        Assert.Equal("Opacity", Strings.Opacity);
        Assert.Equal("Colour opacity, 0–100%. 0 is transparent; 100 is fully opaque.", Strings.OpacityTip);
        Assert.Equal("%", Strings.PercentUnit);
        Assert.Equal("#FF0000 · 50%", Strings.ColorOpacitySummary("#FF0000", "50"));
    }

    [Fact]
    public void Messages_come_from_the_compiled_English_resources()
    {
        Assert.Equal("Show on screen", Strings.ShowOnScreen);
        Assert.Equal("mine – Marquee Theme Editor", Strings.WindowTitle("mine"));
        Assert.Equal("3 problems", Strings.Problems(3));
    }

    [Fact]
    public void The_resources_and_the_Strings_members_match_both_ways()
    {
        var keys = StringResources.English(Strings.ResourceManager).Keys.Order(StringComparer.Ordinal);
        var members = StringResources.MessageNames(typeof(Strings)).Order(StringComparer.Ordinal);

        Assert.Equal(keys, members);
    }

    [Fact]
    public void Every_message_has_text()
    {
        foreach (var (key, text) in StringResources.English(Strings.ResourceManager))
            Assert.False(string.IsNullOrWhiteSpace(text), $"{key} is empty.");
    }

    [Fact]
    public void Plain_messages_have_no_placeholders()
    {
        foreach (var property in StringResources.Properties(typeof(Strings)))
            Assert.True(StringResources.PlaceholderCount((string)property.GetValue(null)!) == 0, $"{property.Name} has a placeholder; make it a method.");
    }

    [Fact]
    public void Each_method_takes_one_argument_per_placeholder()
    {
        var english = StringResources.English(Strings.ResourceManager);
        foreach (var method in StringResources.Methods(typeof(Strings)))
        {
            Assert.Equal(method.GetParameters().Length, StringResources.PlaceholderCount(english[method.Name]));
            // string.Format throws on a placeholder with no argument, so this catches a {2} among two parameters.
            Assert.IsType<string>(method.Invoke(null, StringResources.DummyArguments(method)));
        }
    }
}
