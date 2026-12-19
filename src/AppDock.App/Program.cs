using Avalonia;
using AppDock.Core.Services;

namespace AppDock.App;

internal static class Program
{
    private static SingleInstanceGuard? _instanceGuard;

    internal static SingleInstanceGuard? InstanceGuard => Volatile.Read(ref _instanceGuard);

    [STAThread]
    public static void Main(string[] args)
    {
        var isPostUpdate = args.Any(static a => string.Equals(a, "--post-update", StringComparison.OrdinalIgnoreCase));
        var waitTimeout = isPostUpdate ? TimeSpan.FromSeconds(5) : TimeSpan.Zero;

        var guard = SingleInstanceGuard.TryAcquire(AppContext.BaseDirectory, waitTimeout);
        if (!guard.IsPrimaryInstance)
        {
            // Fokuskan instance AppDock yang sudah aktif lalu keluar bersih tanpa OS MessageBox
            guard.SignalExistingInstance();
            guard.Dispose();
            return;
        }

        Interlocked.Exchange(ref _instanceGuard, guard);
        try
        {
            BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
        }
        finally
        {
            ReleaseInstanceGuard();
        }
    }

    internal static void ReleaseInstanceGuard()
    {
        var active = Interlocked.Exchange(ref _instanceGuard, null);
        active?.ReleaseForRestart();
    }

    public static AppBuilder BuildAvaloniaApp()
        => AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .LogToTrace();
}
