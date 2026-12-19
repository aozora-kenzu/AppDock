using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Platform.Storage;
using AppDock.App.ViewModels;

namespace AppDock.App.Views.Modals;

public partial class EditAppModal : UserControl
{
    public EditAppModal()
    {
        InitializeComponent();
    }

    private async void OnBrowseTargetClick(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null || DataContext is not MainWindowViewModel vm) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select Application, Shortcut, or Script",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Launchable Targets") { Patterns = ["*.exe", "*.lnk", "*.bat", "*.cmd", "*.ps1", "*.url"] },
                FilePickerFileTypes.All
            ]
        });

        var picked = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(picked))
        {
            vm.PopulateEditAppFromPickedFile(picked);
        }
    }

    private async void OnBrowseWorkDirClick(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null || DataContext is not MainWindowViewModel vm) return;

        var folders = await topLevel.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Select Working Directory",
            AllowMultiple = false
        });

        var picked = folders.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(picked))
        {
            vm.EditAppWorkingDir = picked;
        }
    }

    private async void OnBrowseIconClick(object? sender, RoutedEventArgs e)
    {
        var topLevel = TopLevel.GetTopLevel(this);
        if (topLevel is null || DataContext is not MainWindowViewModel vm) return;

        var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Select Custom Icon",
            AllowMultiple = false,
            FileTypeFilter =
            [
                new FilePickerFileType("Icons & Images") { Patterns = ["*.ico", "*.png", "*.jpg", "*.jpeg", "*.bmp", "*.exe"] },
                FilePickerFileTypes.All
            ]
        });

        var picked = files.FirstOrDefault()?.TryGetLocalPath();
        if (!string.IsNullOrWhiteSpace(picked))
        {
            vm.EditAppCustomIconPath = picked;
        }
    }
}
