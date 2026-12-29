using System.Windows;
using KaloZip.App.Services;

namespace KaloZip.App.Views;

/// <summary>Small reusable prompt for renames, comments (multi-line) and passwords.</summary>
public partial class TextPromptWindow : Window
{
    private readonly bool _isPassword;

    public TextPromptWindow(string title, string message, string initialText, bool multiline, bool isPassword, string okLabel = "OK")
    {
        InitializeComponent();
        Title = title;
        MessageText.Text = message;
        _isPassword = isPassword;
        OkButton.Content = okLabel;

        if (isPassword)
        {
            InputBox.Visibility = Visibility.Collapsed;
            PasswordInput.Visibility = Visibility.Visible;
        }
        else
        {
            InputBox.Text = initialText ?? "";
            InputBox.AcceptsReturn = multiline;
            // A single-line prompt must not wrap or cap its height at one line, otherwise a long name
            // wraps inside a fixed-height box and gets clipped.
            InputBox.TextWrapping = multiline ? TextWrapping.Wrap : TextWrapping.NoWrap;
            InputBox.VerticalScrollBarVisibility = multiline ? System.Windows.Controls.ScrollBarVisibility.Auto : System.Windows.Controls.ScrollBarVisibility.Disabled;
            InputBox.MinHeight = multiline ? 120 : 34;
            if (multiline)
            {
                InputBox.MaxHeight = 220;
            }
            InputBox.VerticalContentAlignment = multiline ? VerticalAlignment.Top : VerticalAlignment.Center;
        }

        Loaded += (_, _) =>
        {
            if (_isPassword)
            {
                PasswordInput.Focus();
                return;
            }

            InputBox.Focus();
            if (multiline)
            {
                InputBox.CaretIndex = InputBox.Text.Length;
            }
            else
            {
                // Select the file name without its extension so typing replaces just the name.
                var extension = System.IO.Path.GetExtension(InputBox.Text);
                var stemLength = Math.Max(0, InputBox.Text.Length - extension.Length);
                InputBox.Select(0, stemLength);
                // Selecting moves the caret to the end; scroll back after layout so long names still show from the start.
                Dispatcher.BeginInvoke(new Action(() => InputBox.ScrollToHorizontalOffset(0)),
                    System.Windows.Threading.DispatcherPriority.Background);
            }
        };

        this.FollowTheme();
    }

    public string ResponseText => _isPassword ? PasswordInput.Password : InputBox.Text;

    private void OnOk(object sender, RoutedEventArgs e)
    {
        if (_isPassword && string.IsNullOrEmpty(PasswordInput.Password))
        {
            ErrorText.Text = "Enter the password.";
            ErrorText.Visibility = Visibility.Visible;
            PasswordInput.Focus();
            return;
        }

        DialogResult = true;
    }
}
