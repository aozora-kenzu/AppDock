using Avalonia.Media;
using Avalonia.Media.Imaging;
using CommunityToolkit.Mvvm.ComponentModel;
using AppDock.Core.Models;

namespace AppDock.App.ViewModels;

public sealed partial class AppCardViewModel : ObservableObject
{
    public AppEntry Model { get; }

    [ObservableProperty] private Bitmap? _iconBitmap;
    [ObservableProperty] private bool _isPinned;
    [ObservableProperty] private bool _isMissing;
    [ObservableProperty] private int _launchCount;
    [ObservableProperty] private string _name = string.Empty;
    [ObservableProperty] private string _category = string.Empty;
    [ObservableProperty] private string _targetPathDisplay = string.Empty;
    [ObservableProperty] private string _tagsSummary = string.Empty;
    [ObservableProperty] private bool _runAsAdmin;
    [ObservableProperty] private bool _isRunning;
    [ObservableProperty] private bool _showDropIndicatorLeft;
    [ObservableProperty] private bool _showDropIndicatorRight;
    [ObservableProperty] private bool _isDraggingInDock;

    public string Id => Model.Id;
    public LaunchTargetKind TargetKind => Model.TargetKind;
    public string PinMenuHeader => IsPinned ? "Unpin from Dock" : "Pin to Dock";
    public bool HasIcon => IconBitmap is not null;
    public bool ShowFallbackIcon => IconBitmap is null;
    public bool HasTags => !string.IsNullOrWhiteSpace(TagsSummary);
    public string FallbackIconName => TargetKind switch
    {
        LaunchTargetKind.BatchScript or LaunchTargetKind.PowerShellScript => "terminal",
        LaunchTargetKind.InternetShortcut => "globe",
        LaunchTargetKind.Shortcut => "external-link",
        _ => "rocket"
    };

    public AppCardViewModel(AppEntry model, Bitmap? iconBitmap)
    {
        Model = model;
        _iconBitmap = iconBitmap;
        SyncFromModel();
    }

    public void SyncFromModel()
    {
        Name = Model.Name;
        Category = string.IsNullOrWhiteSpace(Model.Category) ? "General" : Model.Category;
        TargetPathDisplay = Model.TargetPath;
        IsPinned = Model.IsPinned;
        IsMissing = Model.IsMissing;
        LaunchCount = Model.LaunchCount;
        RunAsAdmin = Model.RunAsAdmin;
        TagsSummary = Model.Tags.Count > 0 ? string.Join(" · ", Model.Tags.Take(3)) : string.Empty;
        OnPropertyChanged(nameof(HasTags));
    }

    partial void OnIconBitmapChanged(Bitmap? value)
    {
        OnPropertyChanged(nameof(HasIcon));
        OnPropertyChanged(nameof(ShowFallbackIcon));
    }

    partial void OnIsPinnedChanged(bool value)
    {
        OnPropertyChanged(nameof(PinMenuHeader));
    }
}

public sealed partial class CategoryNavItem : ObservableObject
{
    public string Name { get; init; } = string.Empty;
    [ObservableProperty] private int _count;
    [ObservableProperty] private bool _isActive;
}

public sealed partial class ScanSourceItemViewModel : ObservableObject
{
    public ScanSource Model { get; }
    [ObservableProperty] private bool _isActive;
    [ObservableProperty] private int _discoveredCount;
    [ObservableProperty] private string _lastScannedDisplay = "Never";

    public string Id => Model.Id;
    public string Name => Model.Name;
    public string FolderPath => Model.FolderPath;
    public ScanSourceMode Mode => Model.Mode;
    public int MaxDepth => Model.MaxDepth;
    public bool AutoWatch => Model.AutoWatch;

    public ScanSourceItemViewModel(ScanSource model)
    {
        Model = model;
        SyncFromModel();
    }

    public void SyncFromModel()
    {
        DiscoveredCount = Model.DiscoveredCount;
        LastScannedDisplay = Model.LastScannedUtc.HasValue
            ? Model.LastScannedUtc.Value.ToLocalTime().ToString("HH:mm")
            : "Never";
    }
}

public sealed partial class ScanCandidateItemViewModel : ObservableObject
{
    public ScanCandidate Model { get; }
    [ObservableProperty] private bool _isSelected;

    public string DisplayName => Model.DisplayName;
    public string RelativeDisplayPath => Model.RelativeDisplayPath;
    public string SuggestedCategory => Model.SuggestedCategory;
    public LaunchTargetKind TargetKind => Model.TargetKind;

    public ScanCandidateItemViewModel(ScanCandidate model)
    {
        Model = model;
        _isSelected = model.IsSelected;
    }

    partial void OnIsSelectedChanged(bool value)
    {
        Model.IsSelected = value;
    }
}

public sealed class ToastItemViewModel
{
    public string Id { get; } = Guid.NewGuid().ToString("N");
    public string Title { get; init; } = string.Empty;
    public string Message { get; init; } = string.Empty;
    public AppLogLevel Level { get; init; } = AppLogLevel.Info;

    public string IconName => Level switch
    {
        AppLogLevel.Success => "check-circle",
        AppLogLevel.Warning => "alert",
        AppLogLevel.Error => "alert",
        _ => "info"
    };

    public IBrush AccentBrush => Level switch
    {
        AppLogLevel.Success => SolidColorBrush.Parse("#3fb950"),
        AppLogLevel.Warning => SolidColorBrush.Parse("#e3b341"),
        AppLogLevel.Error => SolidColorBrush.Parse("#f85149"),
        _ => SolidColorBrush.Parse("#58a6ff")
    };
}
