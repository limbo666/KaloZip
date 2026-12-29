using System.Windows;
using KaloZip.App.Services;
using KaloZip.Core.Models;

namespace KaloZip.App.Views;

/// <summary>Asks how to handle a file that already exists. Optionally remembers the answer for the rest of the extraction.</summary>
public partial class ConflictWindow : Window
{
    public ConflictWindow(string fileName, string folder, bool isFolder = false)
    {
        InitializeComponent();
        HeadlineText.Text = $"'{fileName}' already exists";
        DetailText.Text = isFolder
            ? $"A folder named '{fileName}' already exists in:\n{folder}"
            : $"A file with this name already exists in:\n{folder}\n\nReplace it, keep both copies, or skip this file.";
        ApplyAllBox.Visibility = isFolder ? Visibility.Collapsed : Visibility.Visible;
        this.FollowTheme();
    }

    public ConflictChoice Choice { get; private set; } = new(ConflictDecision.Cancel, false);

    private void Commit(ConflictDecision decision)
    {
        Choice = new ConflictChoice(decision, ApplyAllBox.IsChecked == true);
        DialogResult = true;
    }

    private void OnReplace(object sender, RoutedEventArgs e) => Commit(ConflictDecision.Overwrite);

    private void OnKeepBoth(object sender, RoutedEventArgs e) => Commit(ConflictDecision.AutoRename);

    private void OnSkip(object sender, RoutedEventArgs e) => Commit(ConflictDecision.Skip);
}
