using System.Windows;
using KaloZip.App.Services;
using KaloZip.App.ViewModels;

namespace KaloZip.App.Views;

public partial class ExtractWindow : Window
{
    private readonly ExtractDialogViewModel _viewModel;

    public ExtractWindow(ExtractDialogViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += (_, _) =>
        {
            if (!string.IsNullOrEmpty(viewModel.Password))
            {
                PasswordInput.Password = viewModel.Password;
            }
        };
        this.FollowTheme();
    }

    private void OnBrowseDestination(object sender, RoutedEventArgs e)
    {
        var folder = new DialogService().PickFolder("Choose a folder to extract to", _viewModel.Destination, this);
        if (folder is not null)
        {
            _viewModel.Destination = folder;
        }
    }

    private void OnPasswordChanged(object sender, RoutedEventArgs e)
    {
        _viewModel.Password = PasswordInput.Password;
    }

    private void OnExtract(object sender, RoutedEventArgs e)
    {
        if (_viewModel.TryCommit())
        {
            DialogResult = true;
        }
    }
}
