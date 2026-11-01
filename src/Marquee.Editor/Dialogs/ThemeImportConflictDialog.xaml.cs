using System.Windows;
using System.Windows.Controls;
using Marquee.Editor.Resources;
using Marquee.Editor.Session;

namespace Marquee.Editor.Dialogs;

public partial class ThemeImportConflictDialog : Window
{
    readonly string _suggested;
    readonly bool _nameExists;
    readonly Func<string, string?> _nameProblem;

    public ThemeImportConflictDialog(string suggestedName, bool nameExists, Func<string, string?> nameProblem)
    {
        _suggested = suggestedName.Trim();
        _nameExists = nameExists;
        _nameProblem = nameProblem;
        InitializeComponent();
        Explanation.Text = nameExists ? Strings.ThemeImportConflict(suggestedName) : Strings.ThemeImportChooseName;
        ReplaceButton.Visibility = nameExists ? Visibility.Visible : Visibility.Collapsed;
        NameBox.Text = suggestedName;
        NameBox.SelectAll();
        Refresh();
    }

    public ThemeImportChoice? Choice { get; private set; }

    bool OriginalName => string.Equals(NameBox.Text.Trim(), _suggested, StringComparison.OrdinalIgnoreCase);

    void Refresh()
    {
        if (Problem is null || RenameButton is null || ReplaceButton is null) return;
        var problem = _nameProblem(NameBox.Text);
        Problem.Text = problem ?? "";
        RenameButton.IsEnabled = problem is null && (!_nameExists || !OriginalName);
        ReplaceButton.IsEnabled = problem is null && _nameExists && OriginalName;
    }

    void OnTextChanged(object sender, TextChangedEventArgs e) => Refresh();

    void OnRename(object sender, RoutedEventArgs e)
    {
        Refresh();
        if (!RenameButton.IsEnabled) return;
        Choice = new(NameBox.Text.Trim(), false);
        DialogResult = true;
    }

    void OnReplace(object sender, RoutedEventArgs e)
    {
        Refresh();
        if (!ReplaceButton.IsEnabled) return;
        Choice = new(NameBox.Text.Trim(), true);
        DialogResult = true;
    }
}
