using System.Windows;
using KaloZip.App.Services;
using KaloZip.App.ViewModels;

namespace KaloZip.App.Views;

/// <summary>Info / Properties window for archives and folders.</summary>
public partial class InfoWindow : Window
{
    public InfoWindow(InfoModel model)
    {
        InitializeComponent();
        DataContext = model;
        this.FollowTheme();
    }
}
