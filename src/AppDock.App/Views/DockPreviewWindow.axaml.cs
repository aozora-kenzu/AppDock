using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using AppDock.App.Services;
using AppDock.App.ViewModels;
using AppDock.Core.Models;

namespace AppDock.App.Views;

public sealed partial class DockWindowPreviewItemViewModel : ObservableObject, IDisposable
{
    public IntPtr Hwnd { get; }
    public Bitmap? AppIcon { get; }
    public string FallbackIconName { get; }
    public int CardWidth { get; }
    public int ThumbnailHeight { get; }

    [ObservableProperty] private string _title;
    [ObservableProperty] private bool _isMinimized;
    [ObservableProperty] private WriteableBitmap? _thumbnail;

    public bool HasAppIcon => AppIcon is not null;
    public bool ShowFallbackIcon => AppIcon is null;
    public bool HasThumbnail => Thumbnail is not null;
    public bool ShowThumbnailFallback => Thumbnail is null;
    public string FallbackStatusText => IsMinimized ? "Minimized · Click to restore" : "Click to focus";

    public DockWindowPreviewItemViewModel(
        RunningAppWindowInfo info,
        Bitmap? appIcon,
        string fallbackIconName,
        int cardWidth,
        int thumbnailHeight,
        WriteableBitmap? initialThumbnail)
    {
        Hwnd = info.Hwnd;
        _title = info.Title;
        _isMinimized = info.IsMinimized;
        AppIcon = appIcon;
        FallbackIconName = fallbackIconName;
        CardWidth = cardWidth;
        ThumbnailHeight = thumbnailHeight;
        _thumbnail = initialThumbnail;
    }

    public void UpdateThumbnail(WriteableBitmap? nextBitmap, string nextTitle, bool nextMinimized)
    {
        Title = nextTitle;
        IsMinimized = nextMinimized;
        OnPropertyChanged(nameof(FallbackStatusText));

        if (nextBitmap is not null)
        {
            var prev = Thumbnail;
            Thumbnail = nextBitmap;
            prev?.Dispose();
        }
    }

    partial void OnThumbnailChanged(WriteableBitmap? value)
    {
        OnPropertyChanged(nameof(HasThumbnail));
        OnPropertyChanged(nameof(ShowThumbnailFallback));
    }

    public void Dispose()
    {
        var bmp = Thumbnail;
        Thumbnail = null;
        bmp?.Dispose();
    }
}

// Popup Live Window Highlight Preview di atas ikon Dock (mirip Windows Taskbar Preview, support 1 & multi-window)
public partial class DockPreviewWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const int WsExNoActivate = 0x08000000;

    private readonly DockViewModel _vm;
    private readonly ObservableCollection<DockWindowPreviewItemViewModel> _items = [];
    private readonly DispatcherTimer _liveRefreshTimer;
    private readonly DispatcherTimer _animTimer;
    private readonly Stopwatch _animWatch = new();
    private readonly TranslateTransform _previewSlideTransform = new();

    private AppEntry? _currentEntry;
    private Bitmap? _currentAppIcon;
    private string _currentFallbackIcon = "rocket";
    private int _anchorCenterX;
    private int _anchorTopY;
    private bool _isRefreshing;
    private bool _allowRealClose;

    private bool _animOpening;
    private double _animStartOpacity;
    private double _animTargetOpacity;
    private double _animStartOffsetY;
    private double _animTargetOffsetY;
    private double _animDurationMs = 150;

    public bool IsPointerInsidePreview { get; private set; }
    public string? ActiveAppId => _currentEntry?.Id;

    public event Action? PointerEnteredPreview;
    public event Action? PointerExitedPreview;
    public event Action? WindowActivatedFromPreview;

    public DockPreviewWindow()
    {
        InitializeComponent();
        if (PreviewShellBorder is not null)
        {
            PreviewShellBorder.RenderTransform = _previewSlideTransform;
        }
        _vm = null!;
        _liveRefreshTimer = new DispatcherTimer();
        _animTimer = new DispatcherTimer();
    }

    public DockPreviewWindow(DockViewModel dockViewModel) : this()
    {
        _vm = dockViewModel;
        PreviewItemsControl.ItemsSource = _items;

        Opened += (_, _) => ApplyNonActivatingToolWindowStyle();
        SizeChanged += (_, _) => RepositionAboveAnchor();
        Closing += OnWindowClosing;

        PointerEntered += (_, _) =>
        {
            IsPointerInsidePreview = true;
            PointerEnteredPreview?.Invoke();
        };
        PointerExited += (_, _) =>
        {
            IsPointerInsidePreview = false;
            PointerExitedPreview?.Invoke();
        };

        _liveRefreshTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(450) };
        _liveRefreshTimer.Tick += (_, _) => _ = RefreshLiveThumbnailsAsync();

        _animTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        _animTimer.Tick += OnAnimationTick;
    }

    public void ApplyAnimationClasses(bool enableAnimations)
    {
        Classes.Set("reduced-motion", !enableAnimations);
    }

    public async Task ShowForAppAsync(
        AppEntry entry,
        Bitmap? appIcon,
        string fallbackIconName,
        int anchorCenterX,
        int anchorTopY,
        CancellationToken ct)
    {
        var cardWidth = _vm.WindowPreviewWidth;
        var thumbHeight = _vm.WindowPreviewHeight;
        var captureW = Math.Max(160, cardWidth - 18);

        var captured = await Task.Run(() =>
        {
            if (ct.IsCancellationRequested) return null;
            var wins = RunningWindowService.FindMatchingWindows(entry);
            if (wins.Count == 0) return new List<(RunningAppWindowInfo Info, WriteableBitmap? Bitmap)>();

            var result = new List<(RunningAppWindowInfo Info, WriteableBitmap? Bitmap)>(wins.Count);
            foreach (var w in wins.Take(8))
            {
                if (ct.IsCancellationRequested) break;
                var bmp = RunningWindowService.CaptureWindowThumbnail(w.Hwnd, captureW, thumbHeight);
                result.Add((w, bmp));
            }
            return result;
        }, ct);

        if (ct.IsCancellationRequested || captured is null)
        {
            if (captured is not null)
            {
                foreach (var (_, bmp) in captured) bmp?.Dispose();
            }
            return;
        }

        await Dispatcher.UIThread.InvokeAsync(() =>
        {
            if (ct.IsCancellationRequested)
            {
                foreach (var (_, bmp) in captured) bmp?.Dispose();
                return;
            }

            if (captured.Count == 0)
            {
                HidePreview(immediate: false);
                return;
            }

            var wasVisible = IsVisible;
            var switchingApp = _currentEntry is not null &&
                               !string.Equals(_currentEntry.Id, entry.Id, StringComparison.OrdinalIgnoreCase);

            _currentEntry = entry;
            _currentAppIcon = appIcon;
            _currentFallbackIcon = fallbackIconName;
            _anchorCenterX = anchorCenterX;
            _anchorTopY = anchorTopY;

            ClearItems();
            foreach (var (info, bmp) in captured)
            {
                _items.Add(new DockWindowPreviewItemViewModel(info, appIcon, fallbackIconName, cardWidth, thumbHeight, bmp));
            }

            UpdateMaxWidthConstraint();
            Topmost = true;

            if (!wasVisible)
            {
                var reducedMotion = Classes.Contains("reduced-motion");
                if (PreviewShellBorder is not null)
                {
                    PreviewShellBorder.Opacity = reducedMotion ? 1.0 : 0.0;
                    _previewSlideTransform.Y = reducedMotion ? 0.0 : 10.0;
                }

                Show();
                ApplyNonActivatingToolWindowStyle();
                Dispatcher.UIThread.Post(RepositionAboveAnchor, DispatcherPriority.Render);

                if (!reducedMotion)
                {
                    StartAnimation(opening: true, durationMs: 145);
                }
            }
            else
            {
                // Jika sedang dalam proses animasi tutup, batalkan & tampilkan kembali mulus
                if (_animTimer.IsEnabled && !_animOpening)
                {
                    StartAnimation(opening: true, durationMs: 120);
                }
                if (switchingApp)
                {
                    Dispatcher.UIThread.Post(RepositionAboveAnchor, DispatcherPriority.Render);
                }
                else
                {
                    RepositionAboveAnchor();
                }
            }

            if (!_liveRefreshTimer.IsEnabled)
            {
                _liveRefreshTimer.Start();
            }
        });
    }

    public void HidePreview(bool immediate = false)
    {
        _liveRefreshTimer.Stop();
        IsPointerInsidePreview = false;

        if (!IsVisible)
        {
            _animTimer.Stop();
            _currentEntry = null;
            ClearItems();
            return;
        }

        if (immediate || Classes.Contains("reduced-motion"))
        {
            _animTimer.Stop();
            Hide();
            _currentEntry = null;
            ClearItems();
            return;
        }

        StartAnimation(opening: false, durationMs: 120);
    }

    public bool ContainsScreenPoint(int x, int y, int padPx = 12)
    {
        if (!IsVisible) return false;
        try
        {
            var screen = Screens?.Primary;
            var scaling = screen is not null && screen.Scaling > 0 ? screen.Scaling : 1.0;
            var wPx = (int)Math.Round((Bounds.Width > 10 ? Bounds.Width : DesiredSize.Width) * scaling);
            var hPx = (int)Math.Round((Bounds.Height > 10 ? Bounds.Height : DesiredSize.Height) * scaling);

            return x >= Position.X - padPx &&
                   x <= Position.X + wPx + padPx &&
                   y >= Position.Y - padPx &&
                   y <= Position.Y + hPx + padPx;
        }
        catch
        {
            return false;
        }
    }

    public void ForceClose()
    {
        _allowRealClose = true;
        _liveRefreshTimer.Stop();
        _animTimer.Stop();
        ClearItems();
        Close();
    }

    private async Task RefreshLiveThumbnailsAsync()
    {
        if (_isRefreshing || !IsVisible || _currentEntry is null) return;
        _isRefreshing = true;

        var entry = _currentEntry;
        var cardWidth = _vm.WindowPreviewWidth;
        var thumbHeight = _vm.WindowPreviewHeight;
        var captureW = Math.Max(160, cardWidth - 18);

        try
        {
            var snapshot = await Task.Run(() =>
            {
                var wins = RunningWindowService.FindMatchingWindows(entry);
                var result = new List<(RunningAppWindowInfo Info, WriteableBitmap? Bitmap)>(wins.Count);
                foreach (var w in wins.Take(8))
                {
                    var bmp = RunningWindowService.CaptureWindowThumbnail(w.Hwnd, captureW, thumbHeight);
                    result.Add((w, bmp));
                }
                return result;
            });

            await Dispatcher.UIThread.InvokeAsync(() =>
            {
                if (!IsVisible || _currentEntry is null || !string.Equals(_currentEntry.Id, entry.Id, StringComparison.OrdinalIgnoreCase))
                {
                    foreach (var (_, bmp) in snapshot) bmp?.Dispose();
                    return;
                }

                if (snapshot.Count == 0)
                {
                    HidePreview(immediate: false);
                    return;
                }

                // Cek apakah daftar HWND sama; jika sama, update in-place agar tidak berkedip
                var sameWindows = snapshot.Count == _items.Count &&
                                  snapshot.Zip(_items).All(pair => pair.First.Info.Hwnd == pair.Second.Hwnd);

                if (sameWindows)
                {
                    for (var i = 0; i < snapshot.Count; i++)
                    {
                        var (info, bmp) = snapshot[i];
                        _items[i].UpdateThumbnail(bmp, info.Title, info.IsMinimized);
                    }
                }
                else
                {
                    ClearItems();
                    foreach (var (info, bmp) in snapshot)
                    {
                        _items.Add(new DockWindowPreviewItemViewModel(info, _currentAppIcon, _currentFallbackIcon, cardWidth, thumbHeight, bmp));
                    }
                    Dispatcher.UIThread.Post(RepositionAboveAnchor, DispatcherPriority.Render);
                }
            });
        }
        catch { }
        finally
        {
            _isRefreshing = false;
        }
    }

    private void StartAnimation(bool opening, double durationMs)
    {
        if (PreviewShellBorder is null)
        {
            if (!opening)
            {
                Hide();
                _currentEntry = null;
                ClearItems();
            }
            return;
        }

        _animOpening = opening;
        _animDurationMs = Math.Max(40, durationMs);
        _animStartOpacity = PreviewShellBorder.Opacity;
        _animTargetOpacity = opening ? 1.0 : 0.0;
        _animStartOffsetY = _previewSlideTransform.Y;
        _animTargetOffsetY = opening ? 0.0 : 10.0;

        _animWatch.Restart();
        if (!_animTimer.IsEnabled) _animTimer.Start();
    }

    private void OnAnimationTick(object? sender, EventArgs e)
    {
        if (PreviewShellBorder is null)
        {
            _animTimer.Stop();
            return;
        }

        var t = Math.Clamp(_animWatch.Elapsed.TotalMilliseconds / _animDurationMs, 0.0, 1.0);
        // Cubic Ease-Out saat muncul, Cubic Ease-In saat menghilang
        var eased = _animOpening
            ? 1.0 - Math.Pow(1.0 - t, 3)
            : t * t;

        PreviewShellBorder.Opacity = _animStartOpacity + (_animTargetOpacity - _animStartOpacity) * eased;
        _previewSlideTransform.Y = _animStartOffsetY + (_animTargetOffsetY - _animStartOffsetY) * eased;

        if (t >= 1.0)
        {
            _animTimer.Stop();
            if (!_animOpening)
            {
                Hide();
                _currentEntry = null;
                ClearItems();
            }
        }
    }

    private void UpdateMaxWidthConstraint()
    {
        var screen = Screens?.Primary;
        if (screen is null) return;

        var scaling = screen.Scaling > 0 ? screen.Scaling : 1.0;
        MaxWidth = Math.Max(360, (screen.Bounds.Width / scaling) - 32);
    }

    private void RepositionAboveAnchor()
    {
        if (!IsVisible) return;
        try
        {
            var screen = Screens?.Primary;
            if (screen is null) return;

            var scaling = screen.Scaling > 0 ? screen.Scaling : 1.0;
            var widthDip = Bounds.Width > 10 ? Bounds.Width : DesiredSize.Width;
            var heightDip = Bounds.Height > 10 ? Bounds.Height : DesiredSize.Height;
            if (widthDip <= 10 || heightDip <= 10) return;

            var pixelWidth = (int)Math.Round(widthDip * scaling);
            var pixelHeight = (int)Math.Round(heightDip * scaling);
            var gapPx = (int)Math.Round(10 * scaling);
            var edgePad = (int)Math.Round(10 * scaling);

            var area = screen.Bounds;
            var x = _anchorCenterX - (pixelWidth / 2);
            x = Math.Clamp(x, area.X + edgePad, Math.Max(area.X + edgePad, area.Right - pixelWidth - edgePad));

            var y = _anchorTopY - pixelHeight - gapPx;
            if (y < area.Y + edgePad) y = area.Y + edgePad;

            Position = new PixelPoint(x, y);
        }
        catch { }
    }

    private void OnPreviewCardPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed) return;
        if (sender is Control ctrl && ctrl.DataContext is DockWindowPreviewItemViewModel item)
        {
            var hwnd = item.Hwnd;
            HidePreview(immediate: true);
            RunningWindowService.ActivateWindow(hwnd);
            WindowActivatedFromPreview?.Invoke();
            e.Handled = true;
        }
    }

    private void OnCloseWindowButtonClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Control ctrl && ctrl.DataContext is DockWindowPreviewItemViewModel item)
        {
            RunningWindowService.CloseWindow(item.Hwnd);
            _items.Remove(item);
            item.Dispose();

            if (_items.Count == 0)
            {
                HidePreview(immediate: false);
            }
            else
            {
                Dispatcher.UIThread.Post(RepositionAboveAnchor, DispatcherPriority.Render);
            }
            e.Handled = true;
        }
    }

    private void OnPreviewPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (PreviewScroller is null) return;
        if (PreviewScroller.Extent.Width <= PreviewScroller.Viewport.Width) return;

        var delta = e.Delta.Y != 0 ? -e.Delta.Y * 48 : -e.Delta.X * 48;
        var nextX = Math.Clamp(PreviewScroller.Offset.X + delta, 0, Math.Max(0, PreviewScroller.Extent.Width - PreviewScroller.Viewport.Width));
        PreviewScroller.Offset = new Vector(nextX, PreviewScroller.Offset.Y);
        e.Handled = true;
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (!_allowRealClose)
        {
            e.Cancel = true;
            HidePreview(immediate: true);
        }
    }

    private void ClearItems()
    {
        foreach (var item in _items)
        {
            item.Dispose();
        }
        _items.Clear();
    }

    private void ApplyNonActivatingToolWindowStyle()
    {
        try
        {
            var hwnd = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (hwnd == IntPtr.Zero) return;

            var exStyle = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
            var desired = exStyle | WsExToolWindow | WsExNoActivate;
            if (exStyle != desired)
            {
                SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(desired));
            }
        }
        catch { }
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
}
