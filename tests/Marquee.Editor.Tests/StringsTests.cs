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
    [Theory]
    [InlineData("portrait-flipped", "landscape", "horizontally")]
    [InlineData("landscape-flipped", "portrait", "vertically")]
    public void Flipped_settings_keep_their_names(string screen, string theme, string mount)
    {
        Assert.Equal($"This theme is {theme}, but your screen is set up as {screen}, so it will show small. Have you mounted the screen {mount}? If you choose Yes, the screen setting changes to {theme}.",
            Strings.SwitchScreenOrientationQuestion(screen, theme));
        Assert.Equal($"This theme is {theme}, but your screen is set up as {screen}, so it will show small. Change the screen setting only if the screen is mounted {mount}.",
            Strings.ScreenOrientationMismatchNote(screen, theme));
    }

    [Fact]
    public void Mount_words_use_parsed_orientation_and_reject_unknown_values()
    {
        Assert.Contains("mounted the screen vertically", Strings.SwitchScreenOrientationQuestion("landscape", "portrait-flipped"));
        Assert.Contains("mounted vertically", Strings.ScreenOrientationMismatchNote("landscape", "portrait-flipped"));
        Assert.Throws<ArgumentException>(() => Strings.SwitchScreenOrientationQuestion("landscape", "sideways"));
        Assert.Throws<ArgumentException>(() => Strings.ScreenOrientationMismatchNote("landscape", "sideways"));
    }

    [Fact]
    public void Screen_orientation_questions_explain_the_mount_and_the_effect_of_yes()
    {
        Assert.Equal("This theme is portrait, but your screen is set up as landscape, so it will show small. Have you mounted the screen vertically? If you choose Yes, the screen setting changes to portrait.",
            Strings.SwitchScreenOrientationQuestion("landscape", "portrait"));
        Assert.Equal("This theme is landscape, but your screen is set up as portrait, so it will show small. Have you mounted the screen horizontally? If you choose Yes, the screen setting changes to landscape.",
            Strings.SwitchScreenOrientationQuestion("portrait", "landscape"));
        Assert.Equal("Couldn't change the screen orientation setting: denied",
            Strings.SwitchScreenOrientationFailed("denied"));
        Assert.Equal("This theme is portrait, but your screen is set up as landscape, so it will show small. Change the screen setting only if the screen is mounted vertically.",
            Strings.ScreenOrientationMismatchNote("landscape", "portrait"));
        Assert.Equal("This theme is landscape, but your screen is set up as portrait, so it will show small. Change the screen setting only if the screen is mounted horizontally.",
            Strings.ScreenOrientationMismatchNote("portrait", "landscape"));
        Assert.Equal("Change screen setting…", Strings.SwitchScreenOrientation);
        Assert.Equal("Asks how the screen is mounted before changing the setting.", Strings.SwitchScreenOrientationTip);
        Assert.Equal("Screen setting changed to portrait.", Strings.SwitchScreenOrientationSucceeded("portrait"));
    }

    [Fact]
    public void Screen_orientation_messages_and_mount_words_follow_swapped_resources() => Sta.Run(() =>
    {
        var original = Strings.ResourceManager;
        try
        {
            Strings.ResourceManager = new ScreenOrientationResources(original);
            Assert.Equal("question portrait / landscape / translated vertical",
                Strings.SwitchScreenOrientationQuestion("landscape", "portrait"));
            Assert.Equal("question landscape / portrait / translated horizontal",
                Strings.SwitchScreenOrientationQuestion("portrait", "landscape"));
            Assert.Equal("failure denied", Strings.SwitchScreenOrientationFailed("denied"));
            Assert.Equal("success portrait", Strings.SwitchScreenOrientationSucceeded("portrait"));
            Assert.Equal("note portrait / landscape / translated vertical",
                Strings.ScreenOrientationMismatchNote("landscape", "portrait"));
            Assert.Equal("note landscape / portrait / translated horizontal",
                Strings.ScreenOrientationMismatchNote("portrait", "landscape"));
            Assert.Equal("translated button", Strings.SwitchScreenOrientation);
            Assert.Equal("translated tooltip", Strings.SwitchScreenOrientationTip);
        }
        finally { Strings.ResourceManager = original; }
    });

    sealed class ScreenOrientationResources(ResourceManager original) : ResourceManager
    {
        public override string? GetString(string name, CultureInfo? culture) => name switch
        {
            "SwitchScreenOrientationQuestion" => "question {1} / {0} / {2}",
            "ScreenMountVertical" => "translated vertical",
            "ScreenMountHorizontal" => "translated horizontal",
            "SwitchScreenOrientationFailed" => "failure {0}",
            "SwitchScreenOrientationSucceeded" => "success {0}",
            "ScreenOrientationMismatchNote" => "note {1} / {0} / {2}",
            "SwitchScreenOrientation" => "translated button",
            "SwitchScreenOrientationTip" => "translated tooltip",
            _ => original.GetString(name, culture),
        };
    }

    [Theory]
    [InlineData(ThemeSharingFailure.AccessDenied, null)]
    [InlineData(ThemeSharingFailure.AccessDenied, "")]
    [InlineData(ThemeSharingFailure.AccessDenied, @"C:\themes\staged: original OS reason")]
    [InlineData(ThemeSharingFailure.TemporarilyLocked, null)]
    [InlineData(ThemeSharingFailure.TemporarilyLocked, "")]
    [InlineData(ThemeSharingFailure.TemporarilyLocked, @"C:\themes\staged: original OS reason")]
    public void Filesystem_failures_use_translated_messages_with_optional_detail(ThemeSharingFailure failure, string? detail)
    {
        var original = Strings.ResourceManager;
        try
        {
            Strings.ResourceManager = new SharingResources(original);
            var message = $"translated ThemeSharing{failure}";
            Assert.Equal(string.IsNullOrEmpty(detail) ? message : $"{message} :: {detail}",
                ThemeSharingMessages.Describe(new ThemeSharingException(failure, detail)));
        }
        finally { Strings.ResourceManager = original; }
    }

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

            var window = new Marquee.Editor.Shell.MainWindow(editor.Model);
            try
            {
                var export = Assert.IsType<System.Windows.Controls.Button>(window.FindName("ExportThemeButton"));
                Assert.Equal("translated ExportThemeMenu", export.Content);
                Assert.Equal("translated ExportThemeTip", export.ToolTip);
                Assert.Equal("translated ExportThemeReadOnlyTip", Strings.ExportThemeReadOnlyTip);
                Assert.Equal("translated ExportThemePausedTip", Strings.ExportThemePausedTip);
                Assert.Equal("translated ExportThemeBusyTip", Strings.ExportThemeBusyTip);
                Assert.Equal("translated ExportThemeDraggingTip", Strings.ExportThemeDraggingTip);
                Assert.Equal("translated ExportThemeMenu",
                    System.Windows.Automation.AutomationProperties.GetName(export));
            }
            finally { window.Close(); }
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
        var originalCulture = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.InvariantCulture;
            var resources = new ResourceManager("Marquee.Editor.Resources.Strings", typeof(Strings).Assembly);
            var accessDenied = resources.GetString("ThemeSharingAccessDenied", CultureInfo.InvariantCulture);
            var temporarilyLocked = resources.GetString("ThemeSharingTemporarilyLocked", CultureInfo.InvariantCulture);
            Assert.NotNull(accessDenied);
            Assert.NotNull(temporarilyLocked);
            Assert.Equal(accessDenied, Strings.ThemeSharingAccessDenied);
            Assert.Equal(temporarilyLocked, Strings.ThemeSharingTemporarilyLocked);
        }
        finally { CultureInfo.CurrentUICulture = originalCulture; }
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
    public void Each_method_supplies_every_placeholder()
    {
        var english = StringResources.English(Strings.ResourceManager);
        foreach (var method in StringResources.Methods(typeof(Strings)))
        {
            // The mounting word is derived from the theme argument; callers still pass just screen and theme.
            var derivedArguments = method.Name is nameof(Strings.SwitchScreenOrientationQuestion)
                or nameof(Strings.ScreenOrientationMismatchNote) ? 1 : 0;
            Assert.Equal(method.GetParameters().Length + derivedArguments, StringResources.PlaceholderCount(english[method.Name]));
            // Invoking the accessor also catches any placeholder it fails to supply to string.Format.
            Assert.IsType<string>(method.Invoke(null, derivedArguments == 1 ? ["landscape", "portrait"] : StringResources.DummyArguments(method)));
        }
    }
}
