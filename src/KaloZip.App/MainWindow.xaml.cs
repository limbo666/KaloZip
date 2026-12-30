using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using KaloZip.App.Services;
using KaloZip.App.ViewModels;
using KaloZip.App.Views;

namespace KaloZip.App;

public partial class MainWindow : Window
{
    private readonly MainViewModel _viewModel;

    public MainWindow(MainViewModel viewModel)
    {
        InitializeComponent();
        _viewModel = viewModel;
        DataContext = viewModel;
        this.FollowTheme();
    }

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        // Delete and Backspace are text-editing keys while a text box has focus; elsewhere they act on the list.
        var focused = Keyboard.FocusedElement;
        if (focused is TextBoxBase or PasswordBox or ComboBox)
        {
            return;
        }

        if (e.Key == Key.Delete && _viewModel.DeleteCommand.CanExecute(null))
        {
            e.Handled = true;
            _viewModel.DeleteCommand.Execute(null);
        }
        else if (e.Key == Key.Back && _viewModel.BackCommand.CanExecute(null))
        {
            e.Handled = true;
            _viewModel.BackCommand.Execute(null);
        }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (BrowseView.IsDraggingOut)
        {
            e.Effects = DragDropEffects.None;
            e.Handled = true;
            return;
        }

        e.Effects = e.Data.GetDataPresent(DataFormats.FileDrop) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        if (BrowseView.IsDraggingOut)
        {
            e.Handled = true;
            return;
        }

        if (e.Data.GetData(DataFormats.FileDrop) is string[] paths && paths.Length > 0)
        {
            e.Handled = true;
            await _viewModel.HandleDropAsync(paths);
        }
    }
}
