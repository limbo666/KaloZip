using System.Windows;
using System.Windows.Media;
using KaloZip.App.Services;

namespace KaloZip.App.Views;

/// <summary>
/// Theme-aware replacement for the native Windows MessageBox so info, error,
/// warning, and confirmation dialogs match KaloZip's active color scheme.
/// </summary>
public partial class MessageDialogWindow : Window
{
    private readonly MessageBoxButton _buttons;
    private MessageBoxResult _result = MessageBoxResult.None;

    private MessageDialogWindow(string message, string title, MessageBoxButton buttons, MessageBoxImage image)
    {
        InitializeComponent();
        this.FollowTheme();

        _buttons = buttons;
        Title = string.IsNullOrWhiteSpace(title) ? "KaloZip" : title;
        HeadingText.Text = Title;
        BodyText.Text = message ?? "";

        ConfigureIcon(image);
        ConfigureButtons(buttons);
    }

    public static MessageBoxResult Show(
        Window? owner,
        string message,
        string title = "KaloZip",
        MessageBoxButton buttons = MessageBoxButton.OK,
        MessageBoxImage image = MessageBoxImage.Information)
    {
        var dialog = new MessageDialogWindow(message, title, buttons, image);
        if (owner is { IsVisible: true })
        {
            dialog.Owner = owner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            dialog.Topmost = true;
        }

        dialog.ShowDialog();
        return dialog._result;
    }

    /// <summary>Shows a themed error dialog with an "Open log" button when a session log is active.</summary>
    public static void ShowErrorWithLogOption(Window? owner, string message, string title)
    {
        var dialog = new MessageDialogWindow(message, title, MessageBoxButton.OK, MessageBoxImage.Error);
        dialog.PrimaryButton.Content = "OK";
        dialog.SecondaryButton.Content = "Open log";
        dialog.SecondaryButton.Visibility = Visibility.Visible;
        dialog.SecondaryButton.IsCancel = false;
        dialog.PrimaryButton.IsCancel = true;

        if (owner is { IsVisible: true })
        {
            dialog.Owner = owner;
            dialog.WindowStartupLocation = WindowStartupLocation.CenterOwner;
        }
        else
        {
            dialog.WindowStartupLocation = WindowStartupLocation.CenterScreen;
            dialog.Topmost = true;
        }

        dialog.ShowDialog();
        if (dialog._result == MessageBoxResult.Cancel)
        {
            SessionLogService.TryOpenLog();
        }
    }

    private void ConfigureIcon(MessageBoxImage image)
    {
        switch (image)
        {
            case MessageBoxImage.Error:
                IconGlyph.Text = "\uEA39"; // StatusErrorFull / ErrorBadge
                IconBadge.Background = TryBrush("DangerSoftBrush", Brushes.MistyRose);
                IconGlyph.Foreground = TryBrush("DangerBrush", Brushes.Crimson);
                break;

            case MessageBoxImage.Warning:
                IconGlyph.Text = "\uE7BA"; // Warning
                IconBadge.Background = TryBrush("BadgeBrush", Brushes.Wheat);
                IconGlyph.Foreground = TryBrush("WarningBrush", Brushes.DarkOrange);
                break;

            case MessageBoxImage.Question:
                IconGlyph.Text = "\uE897"; // Help / Question
                IconBadge.Background = TryBrush("AccentSoftBrush", Brushes.LightGray);
                IconGlyph.Foreground = TryBrush("AccentForegroundBrush", Brushes.SteelBlue);
                break;

            default:
                IconGlyph.Text = "\uE946"; // Info
                IconBadge.Background = TryBrush("AccentSoftBrush", Brushes.LightGray);
                IconGlyph.Foreground = TryBrush("AccentForegroundBrush", Brushes.SteelBlue);
                break;
        }
    }

    private void ConfigureButtons(MessageBoxButton buttons)
    {
        switch (buttons)
        {
            case MessageBoxButton.YesNo:
                PrimaryButton.Content = "Yes";
                SecondaryButton.Content = "No";
                SecondaryButton.Visibility = Visibility.Visible;
                SecondaryButton.IsCancel = true;
                _result = MessageBoxResult.No;
                break;

            case MessageBoxButton.OKCancel:
                PrimaryButton.Content = "OK";
                SecondaryButton.Content = "Cancel";
                SecondaryButton.Visibility = Visibility.Visible;
                SecondaryButton.IsCancel = true;
                _result = MessageBoxResult.Cancel;
                break;

            default:
                PrimaryButton.Content = "OK";
                PrimaryButton.IsCancel = true;
                SecondaryButton.Visibility = Visibility.Collapsed;
                _result = MessageBoxResult.OK;
                break;
        }
    }

    private void OnPrimaryClick(object sender, RoutedEventArgs e)
    {
        _result = _buttons == MessageBoxButton.YesNo ? MessageBoxResult.Yes : MessageBoxResult.OK;
        DialogResult = true;
    }

    private void OnSecondaryClick(object sender, RoutedEventArgs e)
    {
        _result = _buttons == MessageBoxButton.YesNo ? MessageBoxResult.No : MessageBoxResult.Cancel;
        DialogResult = false;
    }

    private static Brush TryBrush(string key, Brush fallback) =>
        Application.Current?.TryFindResource(key) as Brush ?? fallback;
}
