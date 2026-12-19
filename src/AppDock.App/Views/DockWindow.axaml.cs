using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using AppDock.App.ViewModels;

namespace AppDock.App.Views;

// Jendela macOS-style Dock dengan Thin Status Bar opsional, animasi reveal/hide halus (60fps Cubic Ease),
// Auto-Hide reveal delay (Instant 0 ms - 1000 ms), Live Window Hover Highlight Preview (single & multi-window),
// Context Menu (klik kanan), Drag & Drop Reorder ikon, serta Drag & Drop shortcut/aplikasi langsung ke Dock
public partial class DockWindow : Window
{
    private const int GwlExStyle = -20;
    private const int WsExToolWindow = 0x00000080;
    private const int VkLButton = 0x01;
    private const double DragThresholdDip = 7.0;
    private const string DockTileDragFormat = "AppDock.DockTile";

    private readonly DockViewModel _vm;
    private readonly DockPreviewWindow _previewWindow;
    private readonly DispatcherTimer _autoHidePollTimer;
    private readonly DispatcherTimer _dockAnimTimer;
    private readonly DispatcherTimer _previewShowTimer;
    private readonly DispatcherTimer _previewHideTimer;
    private readonly Stopwatch _dockAnimWatch = new();
    private readonly TranslateTransform _dockSlideTransform = new();

    private bool _allowRealClose;
    private bool _autoHideRevealed;
    private int _openFlyoutCount;
    private long _lastPointerInsideTick;
    private long _edgeHoverStartTick;

    // State drag-and-drop reorder ikon di dalam Dock
    private AppCardViewModel? _dragPressCard;
    private PointerPressedEventArgs? _dragPressEventArgs;
    private Point _dragPressStartPoint;
    private bool _isPointerPressedForDrag;
    private string? _draggingDockCardId;
    private long _suppressTileClickUntilTick;

    // State animasi slide + fade 60fps untuk muncul/sembunyi Dock
    private bool _dockAnimShowing;
    private double _dockAnimStartOpacity;
    private double _dockAnimTargetOpacity;
    private double _dockAnimStartY;
    private double _dockAnimTargetY;
    private double _dockAnimDurationMs = 210;

    // State hover preview jendela aplikasi
    private AppCardViewModel? _pendingPreviewCard;
    private Button? _pendingPreviewTile;
    private CancellationTokenSource? _previewCaptureCts;

    public DockWindow()
    {
        InitializeComponent();
        if (DockShellBorder is not null)
        {
            DockShellBorder.RenderTransform = _dockSlideTransform;
        }
        _vm = null!;
        _previewWindow = null!;
        _autoHidePollTimer = new DispatcherTimer();
        _dockAnimTimer = new DispatcherTimer();
        _previewShowTimer = new DispatcherTimer();
        _previewHideTimer = new DispatcherTimer();
    }

    public DockWindow(DockViewModel viewModel) : this()
    {
        _vm = viewModel;
        DataContext = viewModel;

        _previewWindow = new DockPreviewWindow(viewModel);
        _previewWindow.PointerEnteredPreview += () =>
        {
            _previewHideTimer.Stop();
            _lastPointerInsideTick = Environment.TickCount64;
        };
        _previewWindow.PointerExitedPreview += () =>
        {
            _lastPointerInsideTick = Environment.TickCount64;
            SchedulePreviewHide(220);
        };
        _previewWindow.WindowActivatedFromPreview += () =>
        {
            _previewShowTimer.Stop();
            _previewHideTimer.Stop();
        };

        _vm.DockVisibilityOrLayoutChanged += OnDockLayoutChanged;

        AddHandler(DragDrop.DragOverEvent, OnDockDragOver);
        AddHandler(DragDrop.DragLeaveEvent, OnDockDragLeave);
        AddHandler(DragDrop.DropEvent, OnDockDrop);
        AddHandler(PointerPressedEvent, OnDockTunnelPointerPressed, RoutingStrategies.Tunnel);
        AddHandler(PointerMovedEvent, OnDockTunnelPointerMoved, RoutingStrategies.Tunnel);
        AddHandler(PointerReleasedEvent, OnDockTunnelPointerReleased, RoutingStrategies.Tunnel);

        Opened += (_, _) =>
        {
            ApplyToolWindowStyle();
            UpdateDockGeometryAndPosition();
        };
        SizeChanged += (_, _) => RepositionAtBottomCenter();
        Closing += OnWindowClosing;

        // Poll 35 ms agar Auto-Hide Reveal Delay (Instant 0 ms atau kustom ms) presisi dan responsif
        _autoHidePollTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(35) };
        _autoHidePollTimer.Tick += OnAutoHidePollTick;

        _dockAnimTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(15) };
        _dockAnimTimer.Tick += OnDockAnimationTick;

        _previewShowTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(170) };
        _previewShowTimer.Tick += OnPreviewShowTimerTick;

        _previewHideTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(240) };
        _previewHideTimer.Tick += OnPreviewHideTimerTick;

        ApplyDockState();
    }

    public void ApplyAnimationClasses(bool enableAnimations)
    {
        Classes.Set("reduced-motion", !enableAnimations);
        _previewWindow?.ApplyAnimationClasses(enableAnimations);
    }

    public void ApplyDockState()
    {
        if (!_vm.ShowDockWindow)
        {
            _autoHidePollTimer.Stop();
            _autoHideRevealed = false;
            _edgeHoverStartTick = 0;
            CancelPendingPreview(immediateHide: true);
            HideDockImmediate();
            return;
        }

        Topmost = _vm.AlwaysOnTop;

        if (!_vm.ShowWindowHoverPreview)
        {
            CancelPendingPreview(immediateHide: true);
        }

        if (_vm.AutoHide)
        {
            if (!_autoHidePollTimer.IsEnabled) _autoHidePollTimer.Start();
            if (_autoHideRevealed)
            {
                ShowAndPosition(animated: !IsVisible);
            }
            else if (IsVisible && (!_dockAnimTimer.IsEnabled || _dockAnimShowing))
            {
                HideDockSmooth();
            }
        }
        else
        {
            _autoHidePollTimer.Stop();
            _edgeHoverStartTick = 0;
            _autoHideRevealed = true;
            ShowAndPosition(animated: !IsVisible);
        }
    }

    public void ForceClose()
    {
        _allowRealClose = true;
        _autoHidePollTimer.Stop();
        _dockAnimTimer.Stop();
        _previewShowTimer.Stop();
        _previewHideTimer.Stop();
        CancelPreviewCaptureCts();
        _vm.DockVisibilityOrLayoutChanged -= OnDockLayoutChanged;
        _previewWindow?.ForceClose();
        Close();
    }

    private void OnDockLayoutChanged()
    {
        Dispatcher.UIThread.Post(() =>
        {
            ApplyDockState();
            if (IsVisible)
            {
                UpdateDockGeometryAndPosition();
            }
        });
    }

    private void ShowAndPosition(bool animated)
    {
        UpdateMaxWidthConstraint();
        var reducedMotion = Classes.Contains("reduced-motion");

        if (!IsVisible)
        {
            if (DockShellBorder is not null)
            {
                DockShellBorder.Opacity = (animated && !reducedMotion) ? 0.0 : 1.0;
                _dockSlideTransform.Y = (animated && !reducedMotion) ? 26.0 : 0.0;
            }

            Show();
            ApplyToolWindowStyle();
            Topmost = _vm.AlwaysOnTop;
            Dispatcher.UIThread.Post(RepositionAtBottomCenter, DispatcherPriority.Render);

            if (animated && !reducedMotion)
            {
                StartDockVisibilityAnimation(showing: true, durationMs: 210);
            }
            return;
        }

        Topmost = _vm.AlwaysOnTop;

        // Jika Dock sedang berada di tengah animasi menghilang, balikkan mulus ke tampil penuh
        if (_dockAnimTimer.IsEnabled && !_dockAnimShowing)
        {
            if (reducedMotion)
            {
                _dockAnimTimer.Stop();
                if (DockShellBorder is not null) DockShellBorder.Opacity = 1.0;
                _dockSlideTransform.Y = 0.0;
            }
            else
            {
                StartDockVisibilityAnimation(showing: true, durationMs: 170);
            }
        }

        Dispatcher.UIThread.Post(RepositionAtBottomCenter, DispatcherPriority.Render);
    }

    private void HideDockSmooth()
    {
        CancelPendingPreview(immediateHide: false);

        if (!IsVisible)
        {
            _dockAnimTimer.Stop();
            return;
        }

        if (Classes.Contains("reduced-motion"))
        {
            HideDockImmediate();
            return;
        }

        if (_dockAnimTimer.IsEnabled && !_dockAnimShowing)
        {
            return;
        }

        StartDockVisibilityAnimation(showing: false, durationMs: 165);
    }

    private void HideDockImmediate()
    {
        _dockAnimTimer.Stop();
        if (DockShellBorder is not null) DockShellBorder.Opacity = 1.0;
        _dockSlideTransform.Y = 0.0;
        if (IsVisible) Hide();
    }

    private void StartDockVisibilityAnimation(bool showing, double durationMs)
    {
        if (DockShellBorder is null)
        {
            if (!showing && IsVisible) Hide();
            return;
        }

        _dockAnimShowing = showing;
        _dockAnimDurationMs = Math.Max(50, durationMs);
        _dockAnimStartOpacity = DockShellBorder.Opacity;
        _dockAnimTargetOpacity = showing ? 1.0 : 0.0;
        _dockAnimStartY = _dockSlideTransform.Y;
        _dockAnimTargetY = showing ? 0.0 : 22.0;

        _dockAnimWatch.Restart();
        if (!_dockAnimTimer.IsEnabled) _dockAnimTimer.Start();
    }

    private void OnDockAnimationTick(object? sender, EventArgs e)
    {
        if (DockShellBorder is null)
        {
            _dockAnimTimer.Stop();
            return;
        }

        var t = Math.Clamp(_dockAnimWatch.Elapsed.TotalMilliseconds / _dockAnimDurationMs, 0.0, 1.0);

        // Cubic Ease-Out saat muncul (halus & sigap), Cubic Ease-In saat menghilang
        var easedPos = _dockAnimShowing
            ? 1.0 - Math.Pow(1.0 - t, 3)
            : t * t;

        var opacityProgress = _dockAnimShowing
            ? Math.Clamp(t / 0.78, 0.0, 1.0)
            : t;
        var easedOpacity = _dockAnimShowing
            ? 1.0 - Math.Pow(1.0 - opacityProgress, 2)
            : opacityProgress * opacityProgress;

        DockShellBorder.Opacity = _dockAnimStartOpacity + (_dockAnimTargetOpacity - _dockAnimStartOpacity) * easedOpacity;
        _dockSlideTransform.Y = _dockAnimStartY + (_dockAnimTargetY - _dockAnimStartY) * easedPos;

        if (t >= 1.0)
        {
            _dockAnimTimer.Stop();
            DockShellBorder.Opacity = _dockAnimTargetOpacity;
            _dockSlideTransform.Y = _dockAnimTargetY;

            if (!_dockAnimShowing && IsVisible)
            {
                Hide();
            }
        }
    }

    private void UpdateDockGeometryAndPosition()
    {
        UpdateMaxWidthConstraint();
        Dispatcher.UIThread.Post(RepositionAtBottomCenter, DispatcherPriority.Render);
    }

    private void UpdateMaxWidthConstraint()
    {
        var screen = Screens?.Primary;
        if (screen is null) return;

        var scaling = screen.Scaling > 0 ? screen.Scaling : 1.0;
        var logicalWorkWidth = screen.WorkingArea.Width / scaling;
        var maxLogicalWidth = Math.Max(360, logicalWorkWidth * (_vm.MaxWidthPercent / 100.0));
        MaxWidth = maxLogicalWidth;
    }

    private void RepositionAtBottomCenter()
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
            var marginPx = (int)Math.Round(_vm.BottomMargin * scaling);

            // Saat AutoHide aktif atau Windows Taskbar disembunyikan total, jangkar ke tepi bawah layar penuh agar tidak ada celah kosong
            var area = (_vm.AutoHide || _vm.HideWindowsTaskbar) ? screen.Bounds : screen.WorkingArea;
            var x = area.X + Math.Max(0, (area.Width - pixelWidth) / 2);
            var y = area.Bottom - pixelHeight - marginPx;
            if (y < area.Y) y = area.Y;

            Position = new PixelPoint(x, y);
        }
        catch { }
    }

    private void OnAutoHidePollTick(object? sender, EventArgs e)
    {
        if (!_vm.ShowDockWindow || !_vm.AutoHide)
        {
            _autoHidePollTimer.Stop();
            _edgeHoverStartTick = 0;
            return;
        }

        if (!GetCursorPos(out var pt)) return;
        var screen = Screens?.Primary;
        if (screen is null) return;

        var now = Environment.TickCount64;
        var bounds = screen.Bounds;
        var triggerZonePx = 6;
        var nearBottomEdge = pt.X >= bounds.X && pt.X <= bounds.Right && pt.Y >= bounds.Bottom - triggerZonePx;

        if (!_autoHideRevealed)
        {
            if (nearBottomEdge)
            {
                if (_edgeHoverStartTick == 0)
                {
                    _edgeHoverStartTick = now;
                }

                // Saat menyeret file dengan tombol kiri ditahan ke tepi bawah, munculkan Dock instan agar mudah di-drop
                var isDraggingMouse = (GetAsyncKeyState(VkLButton) & 0x8000) != 0;
                var effectiveDelay = isDraggingMouse ? 0 : _vm.AutoHideRevealDelayMs;

                // Cek Auto-Hide Reveal Delay (0 ms = Instant, atau kustom ms dari pengaturan)
                if (now - _edgeHoverStartTick >= effectiveDelay)
                {
                    _autoHideRevealed = true;
                    _edgeHoverStartTick = 0;
                    _lastPointerInsideTick = now;
                    ShowAndPosition(animated: true);
                }
            }
            else
            {
                _edgeHoverStartTick = 0;
            }
            return;
        }

        // Cek apakah kursor masih berada di dalam area Dock atau area Preview Highlight
        var scaling = screen.Scaling > 0 ? screen.Scaling : 1.0;
        var dockWidthPx = (int)Math.Round((Bounds.Width > 10 ? Bounds.Width : 500) * scaling);
        var pad = (int)Math.Round(28 * scaling);

        var insideDock = pt.X >= Position.X - pad &&
                         pt.X <= Position.X + dockWidthPx + pad &&
                         pt.Y >= Position.Y - pad &&
                         pt.Y <= bounds.Bottom;

        var insidePreview = _previewWindow.IsPointerInsidePreview ||
                            _previewWindow.ContainsScreenPoint(pt.X, pt.Y, padPx: 18);

        if (insideDock || nearBottomEdge || _openFlyoutCount > 0 || insidePreview ||
            _draggingDockCardId is not null || _vm.IsExternalFileDragOver)
        {
            _lastPointerInsideTick = now;
            return;
        }

        // Sembunyikan halus setelah kursor keluar selama 500 ms agar tidak kaget saat melintas tipis
        if (now - _lastPointerInsideTick > 500)
        {
            _autoHideRevealed = false;
            _edgeHoverStartTick = 0;
            HideDockSmooth();
        }
    }

    // ==================== LIVE WINDOW HOVER PREVIEW (HIGHLIGHT) ====================

    private void OnDockAppTilePointerEntered(object? sender, PointerEventArgs e)
    {
        if (!_vm.ShowWindowHoverPreview || !IsVisible) return;
        if (_draggingDockCardId is not null || _vm.IsExternalFileDragOver || _openFlyoutCount > 0) return;
        if (sender is not Button tile || tile.DataContext is not AppCardViewModel card) return;

        _previewHideTimer.Stop();
        _pendingPreviewCard = card;
        _pendingPreviewTile = tile;

        // Jika preview sudah tampil (berpindah dari ikon lain), tanggapi hampir instan (60 ms)
        var delayMs = _previewWindow.IsVisible ? 60 : 170;
        _previewShowTimer.Stop();
        _previewShowTimer.Interval = TimeSpan.FromMilliseconds(delayMs);
        _previewShowTimer.Start();
    }

    private void OnDockAppTilePointerExited(object? sender, PointerEventArgs e)
    {
        if (sender is Button tile && ReferenceEquals(_pendingPreviewTile, tile))
        {
            _previewShowTimer.Stop();
            _pendingPreviewTile = null;
            _pendingPreviewCard = null;
        }

        SchedulePreviewHide(240);
    }

    private void OnDockTunnelPointerPressed(object? sender, PointerPressedEventArgs e)
    {
        var props = e.GetCurrentPoint(this).Properties;
        if (props.IsRightButtonPressed)
        {
            CancelPendingPreview(immediateHide: true);
            _isPointerPressedForDrag = false;
            _dragPressCard = null;
            _dragPressEventArgs = null;
            return;
        }

        if (!props.IsLeftButtonPressed) return;
        var (_, card) = FindDropTargetTile(e.Source as Control);
        if (card is null) return;

        _dragPressCard = card;
        _dragPressEventArgs = e;
        _dragPressStartPoint = e.GetPosition(this);
        _isPointerPressedForDrag = true;
    }

    private async void OnDockTunnelPointerMoved(object? sender, PointerEventArgs e)
    {
        if (!_isPointerPressedForDrag || _dragPressCard is null || _dragPressEventArgs is null || _draggingDockCardId is not null)
        {
            return;
        }

        if (!e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            _isPointerPressedForDrag = false;
            _dragPressCard = null;
            _dragPressEventArgs = null;
            return;
        }

        var pos = e.GetPosition(this);
        var dx = pos.X - _dragPressStartPoint.X;
        var dy = pos.Y - _dragPressStartPoint.Y;
        if ((dx * dx + dy * dy) < (DragThresholdDip * DragThresholdDip))
        {
            return;
        }

        var card = _dragPressCard;
        var pressArgs = _dragPressEventArgs;
        _isPointerPressedForDrag = false;
        _dragPressCard = null;
        _dragPressEventArgs = null;
        _draggingDockCardId = card.Id;
        _suppressTileClickUntilTick = Environment.TickCount64 + 600;

        CancelPendingPreview(immediateHide: true);
        card.IsDraggingInDock = true;

        try
        {
            // Lepas capture tombol agar Button tidak memicu Click dan OLE DragDrop berjalan mulus
            e.Pointer.Capture(null);
            var data = new DataTransfer();
            data.Add(DataTransferItem.Create(DataFormat.Text, $"{DockTileDragFormat}:{card.Id}"));
            await DragDrop.DoDragDropAsync(pressArgs, data, DragDropEffects.Move);
        }
        catch { }
        finally
        {
            _draggingDockCardId = null;
            _suppressTileClickUntilTick = Environment.TickCount64 + 260;
            _vm.ClearAllDropIndicators();
            _lastPointerInsideTick = Environment.TickCount64;
        }
    }

    private void OnDockTunnelPointerReleased(object? sender, PointerReleasedEventArgs e)
    {
        _isPointerPressedForDrag = false;
        _dragPressCard = null;
        _dragPressEventArgs = null;
    }

    private void OnDockAppTileClicked(object? sender, RoutedEventArgs e)
    {
        CancelPendingPreview(immediateHide: true);

        if (Environment.TickCount64 < _suppressTileClickUntilTick || _draggingDockCardId is not null)
        {
            e.Handled = true;
            return;
        }

        if (sender is Button { DataContext: AppCardViewModel card })
        {
            _vm.LaunchDockAppCommand.Execute(card);
        }
    }

    // ==================== DRAG & DROP: REORDER IKON + DROP FILE SHORTCUT EKSTERNAL ====================

    private void OnDockDragOver(object? sender, DragEventArgs e)
    {
        _lastPointerInsideTick = Environment.TickCount64;
        CancelPendingPreview(immediateHide: true);

        if (_draggingDockCardId is not null)
        {
            e.DragEffects = DragDropEffects.Move;
            UpdateDropInsertionIndicator(e, excludeCardId: _draggingDockCardId);
            e.Handled = true;
            return;
        }

        if (e.DataTransfer.Contains(DataFormat.File))
        {
            e.DragEffects = DragDropEffects.Copy;
            _vm.IsExternalFileDragOver = true;
            UpdateDropInsertionIndicator(e, excludeCardId: null);
            e.Handled = true;
            return;
        }

        e.DragEffects = DragDropEffects.None;
    }

    private void OnDockDragLeave(object? sender, DragEventArgs e)
    {
        var pos = e.GetPosition(this);
        if (pos.X < 0 || pos.Y < 0 || pos.X > Bounds.Width || pos.Y > Bounds.Height)
        {
            _vm.ClearAllDropIndicators();
            if (_draggingDockCardId is not null)
            {
                var draggedCard = _vm.DockApps.FirstOrDefault(c => string.Equals(c.Id, _draggingDockCardId, StringComparison.OrdinalIgnoreCase));
                if (draggedCard is not null) draggedCard.IsDraggingInDock = true;
            }
        }
    }

    private void OnDockDrop(object? sender, DragEventArgs e)
    {
        _lastPointerInsideTick = Environment.TickCount64;

        try
        {
            var (targetTile, targetCard) = FindDropTargetTile(e.Source as Control);
            var insertAfter = false;
            if (targetTile is not null && targetTile.Bounds.Width > 0)
            {
                var localPt = e.GetPosition(targetTile);
                insertAfter = localPt.X >= targetTile.Bounds.Width / 2.0;
            }

            // 1. Drop internal untuk mengatur ulang urutan ikon di Dock
            if (_draggingDockCardId is not null)
            {
                var draggedId = _draggingDockCardId;
                _draggingDockCardId = null;
                _vm.ClearAllDropIndicators();

                if (targetCard is not null && !string.Equals(targetCard.Id, draggedId, StringComparison.OrdinalIgnoreCase))
                {
                    _vm.ReorderDockApps(draggedId, targetCard.Id, insertAfter);
                    e.Handled = true;
                }
                return;
            }

            // 2. Drop file eksternal (.exe / .lnk / .bat / .cmd / .ps1 / .url) langsung ke Dock
            var files = e.DataTransfer.TryGetFiles();
            _vm.ClearAllDropIndicators();
            if (files is null) return;

            var localPaths = new List<string>();
            foreach (var item in files)
            {
                var local = item.TryGetLocalPath();
                if (!string.IsNullOrWhiteSpace(local))
                {
                    localPaths.Add(local);
                }
            }

            if (localPaths.Count > 0)
            {
                _vm.HandleExternalFilesDroppedOnDock(localPaths, targetCard?.Id, insertAfter);
                e.Handled = true;
            }
        }
        finally
        {
            _vm.ClearAllDropIndicators();
        }
    }

    private void UpdateDropInsertionIndicator(DragEventArgs e, string? excludeCardId)
    {
        var (targetTile, targetCard) = FindDropTargetTile(e.Source as Control);
        var insertAfter = false;
        if (targetTile is not null && targetTile.Bounds.Width > 0)
        {
            var localPt = e.GetPosition(targetTile);
            insertAfter = localPt.X >= targetTile.Bounds.Width / 2.0;
        }

        foreach (var card in _vm.DockApps)
        {
            var isTarget = targetCard is not null &&
                           ReferenceEquals(card, targetCard) &&
                           !string.Equals(card.Id, excludeCardId, StringComparison.OrdinalIgnoreCase);

            card.ShowDropIndicatorLeft = isTarget && !insertAfter;
            card.ShowDropIndicatorRight = isTarget && insertAfter;
        }
    }

    private static (Button? Tile, AppCardViewModel? Card) FindDropTargetTile(Control? ctrl)
    {
        while (ctrl is not null)
        {
            if (ctrl is Button btn && btn.Classes.Contains("dock-app-tile") && btn.DataContext is AppCardViewModel card)
            {
                return (btn, card);
            }
            if (ctrl.DataContext is AppCardViewModel fallbackCard && ctrl is Grid g)
            {
                var innerBtn = g.Children.OfType<Button>().FirstOrDefault(b => b.Classes.Contains("dock-app-tile"));
                if (innerBtn is not null)
                {
                    return (innerBtn, fallbackCard);
                }
            }
            ctrl = ctrl.Parent as Control;
        }
        return (null, null);
    }

    // ==================== CONTEXT MENU (KLIK KANAN) HANDLERS ====================

    private void OnDockContextMenuOpened(object? sender, RoutedEventArgs e)
    {
        _openFlyoutCount++;
        _lastPointerInsideTick = Environment.TickCount64;
        CancelPendingPreview(immediateHide: true);
    }

    private void OnDockContextMenuClosed(object? sender, RoutedEventArgs e)
    {
        _openFlyoutCount = Math.Max(0, _openFlyoutCount - 1);
        _lastPointerInsideTick = Environment.TickCount64;
    }

    private void OnAppMenuLaunchClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: AppCardViewModel card })
        {
            _vm.LaunchDockAppCommand.Execute(card);
        }
    }

    private void OnAppMenuRunAsAdminClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: AppCardViewModel card })
        {
            _vm.LaunchDockAppAsAdminCommand.Execute(card);
        }
    }

    private void OnAppMenuOpenFolderClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: AppCardViewModel card })
        {
            _vm.OpenDockAppFolderCommand.Execute(card);
        }
    }

    private void OnAppMenuCloseWindowsClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: AppCardViewModel card })
        {
            _vm.CloseDockAppWindowsCommand.Execute(card);
        }
    }

    private void OnAppMenuTogglePinClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: AppCardViewModel card })
        {
            _vm.TogglePinDockAppCommand.Execute(card);
        }
    }

    private void OnAppMenuEditClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: AppCardViewModel card })
        {
            _vm.EditDockAppCommand.Execute(card);
        }
    }

    private void OnAppMenuRemoveClick(object? sender, RoutedEventArgs e)
    {
        if (sender is MenuItem { DataContext: AppCardViewModel card })
        {
            _vm.RemoveDockAppCommand.Execute(card);
        }
    }

    private void OnAppMenuDockSettingsClick(object? sender, RoutedEventArgs e)
    {
        _vm.OpenDockSettingsPageCommand.Execute(null);
    }

    private void OnPreviewShowTimerTick(object? sender, EventArgs e)
    {
        _previewShowTimer.Stop();

        if (!_vm.ShowWindowHoverPreview || !IsVisible || _pendingPreviewCard is null || _pendingPreviewTile is null)
        {
            return;
        }

        var card = _pendingPreviewCard;
        var tile = _pendingPreviewTile;

        try
        {
            var tileCenterScreen = tile.PointToScreen(new Point(tile.Bounds.Width / 2.0, 0));
            var anchorCenterX = tileCenterScreen.X;
            var anchorTopY = Position.Y;

            CancelPreviewCaptureCts();
            _previewCaptureCts = new CancellationTokenSource();
            var ct = _previewCaptureCts.Token;

            _ = _previewWindow.ShowForAppAsync(
                card.Model,
                card.IconBitmap,
                card.FallbackIconName,
                anchorCenterX,
                anchorTopY,
                ct);
        }
        catch { }
    }

    private void SchedulePreviewHide(int delayMs)
    {
        _previewHideTimer.Stop();
        _previewHideTimer.Interval = TimeSpan.FromMilliseconds(delayMs);
        _previewHideTimer.Start();
    }

    private void OnPreviewHideTimerTick(object? sender, EventArgs e)
    {
        _previewHideTimer.Stop();

        if (_pendingPreviewCard is not null) return;
        if (_previewWindow.IsPointerInsidePreview) return;

        if (GetCursorPos(out var pt) && _previewWindow.ContainsScreenPoint(pt.X, pt.Y, padPx: 14))
        {
            return;
        }

        CancelPreviewCaptureCts();
        _previewWindow.HidePreview(immediate: false);
    }

    private void CancelPendingPreview(bool immediateHide)
    {
        _previewShowTimer.Stop();
        _previewHideTimer.Stop();
        _pendingPreviewCard = null;
        _pendingPreviewTile = null;
        CancelPreviewCaptureCts();
        _previewWindow?.HidePreview(immediate: immediateHide);
    }

    private void CancelPreviewCaptureCts()
    {
        try
        {
            _previewCaptureCts?.Cancel();
            _previewCaptureCts?.Dispose();
        }
        catch { }
        _previewCaptureCts = null;
    }

    // ==================== FLYOUT & SCROLL HANDLERS ====================

    private void OnDockFlyoutOpened(object? sender, EventArgs e)
    {
        _openFlyoutCount++;
        _lastPointerInsideTick = Environment.TickCount64;
        CancelPendingPreview(immediateHide: true);
    }

    private void OnDockFlyoutClosed(object? sender, EventArgs e)
    {
        _openFlyoutCount = Math.Max(0, _openFlyoutCount - 1);
        _lastPointerInsideTick = Environment.TickCount64;
    }

    private void OnCancelRestartFlyoutClick(object? sender, RoutedEventArgs e)
    {
        RestartButton?.Flyout?.Hide();
    }

    private void OnCancelShutdownFlyoutClick(object? sender, RoutedEventArgs e)
    {
        ShutdownButton?.Flyout?.Hide();
    }

    private void OnVolumePointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        var delta = e.Delta.Y >= 0 ? 4 : -4;
        _vm.StepVolume(delta);
        e.Handled = true;
    }

    private void OnDockIconsPointerWheelChanged(object? sender, PointerWheelEventArgs e)
    {
        if (DockIconScroller is null) return;
        if (DockIconScroller.Extent.Width <= DockIconScroller.Viewport.Width) return;

        var delta = e.Delta.Y != 0 ? -e.Delta.Y * 48 : -e.Delta.X * 48;
        var nextX = Math.Clamp(DockIconScroller.Offset.X + delta, 0, Math.Max(0, DockIconScroller.Extent.Width - DockIconScroller.Viewport.Width));
        DockIconScroller.Offset = new Vector(nextX, DockIconScroller.Offset.Y);
        e.Handled = true;
    }

    private void OnWindowClosing(object? sender, WindowClosingEventArgs e)
    {
        if (!_allowRealClose)
        {
            e.Cancel = true;
            CancelPendingPreview(immediateHide: true);
            HideDockImmediate();
        }
    }

    private void ApplyToolWindowStyle()
    {
        try
        {
            var hwnd = TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
            if (hwnd == IntPtr.Zero) return;

            var exStyle = GetWindowLongPtr(hwnd, GwlExStyle).ToInt64();
            if ((exStyle & WsExToolWindow) == 0)
            {
                SetWindowLongPtr(hwnd, GwlExStyle, new IntPtr(exStyle | WsExToolWindow));
            }
        }
        catch { }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int vKey);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
}
