using System.Windows;
using KaloZip.App.Services;
using KaloZip.App.ViewModels;

namespace KaloZip.App.Views;

public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _viewModel;

    public SettingsWindow(SettingsViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        this.FollowTheme();
    }

    private void OnOk(object sender, RoutedEventArgs e)
    {
        _viewModel.Save();
        DialogResult = true;
    }
}
