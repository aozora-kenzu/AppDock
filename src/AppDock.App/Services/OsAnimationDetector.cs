using System.Runtime.InteropServices;

namespace AppDock.App.Services;

// Membaca flag Windows "Animation effects" (SPI_GETCLIENTAREAANIMATION) untuk kolaborasi dengan ForceSmoothAnimations
public static class OsAnimationDetector
{
    private const uint SPI_GETCLIENTAREAANIMATION = 0x1042;

    public static bool IsWindowsAnimationEnabled()
    {
        try
        {
            if (SystemParametersInfo(SPI_GETCLIENTAREAANIMATION, 0, out var enabled, 0))
            {
                return enabled;
            }
        }
        catch
        {
        }

        return true;
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SystemParametersInfo(uint uiAction, uint uiParam, out bool pvParam, uint fWinIni);
}
