using System.Windows;
using KaloZip.App.Services;
using KaloZip.App.ViewModels;

namespace KaloZip.App.Views;

public partial class AddToArchiveWindow : Window
{
    private readonly AddToArchiveViewModel _viewModel;

    public AddToArchiveWindow(AddToArchiveViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
        this.FollowTheme();
    }

    private void OnBrowseLocation(object sender, RoutedEventArgs e)
    {
        var folder = new DialogService().PickFolder("Choose where to save the archive", _viewModel.Location, this);
        if (folder is not null)
        {
            _viewModel.Location = folder;
        }
    }

    private void OnCreate(object sender, RoutedEventArgs e)
    {
        _viewModel.Password = PasswordBox.Password;
        if (_viewModel.TryCommit())
        {
            DialogResult = true;
        }
    }
}
