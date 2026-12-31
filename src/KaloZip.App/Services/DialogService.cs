using System.Diagnostics.CodeAnalysis;
using System.IO;
using System.Windows;
using KaloZip.App.ViewModels;
using KaloZip.App.Views;
using KaloZip.Core.Models;
using Microsoft.Win32;

namespace KaloZip.App.Services;

public sealed record ConflictChoice(ConflictDecision Decision, bool ApplyToAll);

/// <summary>Central place for message boxes, pickers and dialog windows called from view models.</summary>
[SuppressMessage("Performance", "CA1822:Mark members as static", Justification = "Dialog helpers are an injected instance service so callers stay decoupled from WPF dialogs.")]
public sealed class DialogService
{
    public const string ArchiveFilter =
        "Archives (*.zip;*.7z;*.rar;*.tar;*.gz;*.tgz;*.bz2;*.xz;*.cab;*.iso;*.wim;*.arj;*.lzh;*.001;*.cpio;*.deb;*.rpm;*.chm;*.dmg;*.vhd)|*.zip;*.7z;*.rar;*.tar;*.gz;*.tgz;*.bz2;*.xz;*.cab;*.iso;*.wim;*.arj;*.lzh;*.001;*.cpio;*.deb;*.rpm;*.chm;*.dmg;*.vhd|ZIP archives (*.zip)|*.zip|7Z archives (*.7z)|*.7z|RAR archives (*.rar)|*.rar|All files (*.*)|*.*";

    private static Window? Owner
    {
        get
        {
            var app = Application.Current;
            if (app is null)
            {
                return null;
            }

            return app.Windows.OfType<Window>().FirstOrDefault(w => w.IsActive)
                   ?? (app.MainWindow is { IsVisible: true } main ? main : null);
        }
    }

    public void ShowInfo(string message, string title = "KaloZip") => ShowMessage(message, title, MessageBoxButton.OK, MessageBoxImage.Information);

    public void ShowError(string message, string title = "KaloZip") => ShowMessage(message, title, MessageBoxButton.OK, MessageBoxImage.Error);

    /// <summary>Shows an extraction error with a quick "Open log" button if the rolling session log is active.</summary>
    public void ShowExtractError(string message, string title = "Couldn't extract")
    {
        if (SessionLogService.IsEnabled && SessionLogService.HasLogFile)
        {
            MessageDialogWindow.ShowErrorWithLogOption(
                Owner,
                $"{message}\n\nOpen the session log for details?",
                title);
            return;
        }

        ShowError(message, title);
    }

    public bool Confirm(string message, string title = "KaloZip") =>
        ShowMessage(message, title, MessageBoxButton.YesNo, MessageBoxImage.Question) == MessageBoxResult.Yes;

    public string[] PickFiles(string title, string filter = "All files (*.*)|*.*", bool multiselect = true)
    {
        var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = filter,
            Multiselect = multiselect,
            CheckFileExists = true,
        };

        var owner = Owner;
        var shown = owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
        return shown == true ? dialog.FileNames : Array.Empty<string>();
    }

    public string? PickFile(string title, string filter = ArchiveFilter)
    {
        var dialog = new OpenFileDialog
        {
            Title = title,
            Filter = filter,
            Multiselect = false,
            CheckFileExists = true,
        };

        var owner = Owner;
        var shown = owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
        return shown == true ? dialog.FileName : null;
    }

    public string? PickFolder(string title, string? initialDirectory = null, Window? owner = null)
    {
        var dialog = new OpenFolderDialog { Title = title, Multiselect = false };
        if (!string.IsNullOrEmpty(initialDirectory) && Directory.Exists(initialDirectory))
        {
            dialog.InitialDirectory = initialDirectory;
        }

        owner ??= Owner;
        var shown = owner is null ? dialog.ShowDialog() : dialog.ShowDialog(owner);
        return shown == true ? dialog.FolderName : null;
    }

    public bool ShowAddDialog(AddToArchiveViewModel viewModel)
    {
        var window = new AddToArchiveWindow(viewModel) { Owner = Owner };
        return window.ShowDialog() == true;
    }

    public bool ShowExtractDialog(ExtractDialogViewModel viewModel)
    {
        var window = new ExtractWindow(viewModel) { Owner = Owner };
        return window.ShowDialog() == true;
    }

    public bool ShowSettingsDialog(SettingsViewModel viewModel)
    {
        var window = new SettingsWindow(viewModel) { Owner = Owner };
        return window.ShowDialog() == true;
    }

    public void ShowInfoWindow(InfoModel model)
    {
        var window = new InfoWindow(model) { Owner = Owner };
        window.ShowDialog();
    }

    public string? Prompt(string title, string message, string initialText = "", bool multiline = false, string okLabel = "OK")
    {
        var window = new TextPromptWindow(title, message, initialText, multiline, isPassword: false, okLabel) { Owner = Owner };
        return window.ShowDialog() == true ? window.ResponseText : null;
    }

    public string? PromptPassword(string title, string message)
    {
        var window = new TextPromptWindow(title, message, "", multiline: false, isPassword: true, "Unlock") { Owner = Owner };
        return window.ShowDialog() == true ? window.ResponseText : null;
    }

    public ConflictChoice? AskConflict(string fileName, string folder, bool isFolder = false)
    {
        var window = new ConflictWindow(fileName, folder, isFolder) { Owner = Owner };
        return window.ShowDialog() == true ? window.Choice : null;
    }

    private static MessageBoxResult ShowMessage(string message, string title, MessageBoxButton buttons, MessageBoxImage image) =>
        MessageDialogWindow.Show(Owner, message, title, buttons, image);
}
