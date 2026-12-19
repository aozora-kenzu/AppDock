using System.Diagnostics;
using System.Net.NetworkInformation;
using System.Runtime.InteropServices;
using System.Text;

namespace AppDock.App.Services;

public sealed record SystemStatusSnapshot(
    double CpuPercent,
    double RamPercent,
    double RamUsedGb,
    double RamTotalGb,
    bool HasStorage,
    long StorageUsedBytes,
    long StorageTotalBytes,
    int StorageFreePercent,
    string StorageTooltip,
    double NetDownloadBytesPerSec,
    double NetUploadBytesPerSec,
    bool HasBattery,
    int BatteryPercent,
    bool IsBatteryCharging,
    bool HasAudioEndpoint,
    int VolumePercent,
    bool IsMuted,
    bool WifiConnected,
    bool EthernetConnected,
    string WifiSsid,
    int WifiSignalPercent,
    bool BluetoothAvailable,
    int BluetoothConnectedCount);

// Layanan native Win32 (zero external DLL, zero Registry) untuk membaca metrik sistem, audio, baterai, Wi-Fi, Bluetooth & quick settings
public sealed class SystemStatusService
{
    private ulong _prevIdleTime;
    private ulong _prevKernelTime;
    private ulong _prevUserTime;
    private bool _hasPrevCpuSample;

    private long _prevNetBytesReceived;
    private long _prevNetBytesSent;
    private long _prevNetTimestamp;
    private bool _hasPrevNetSample;

    private static readonly Guid ClsidMmDeviceEnumerator = new("BCDE0395-E52F-467C-8E3D-C4579291692E");
    private static readonly Guid IidIAudioEndpointVolume = new("5CDF2C82-841E-4546-9722-0CF74078229A");

    public SystemStatusSnapshot CaptureSnapshot(
        bool includeCpu,
        bool includeRam,
        bool includeStorage,
        bool includeNet,
        bool includeBattery,
        bool includeAudio,
        bool includeWifi,
        bool includeBluetooth)
    {
        var cpu = includeCpu ? ReadCpuPercent() : 0;
        var (ramPct, ramUsed, ramTotal) = includeRam ? ReadMemoryInfo() : (0, 0, 0);
        var (hasStorage, stUsed, stTotal, stFreePct, stTip) = includeStorage ? ReadStorageInfo() : (false, 0L, 0L, 0, string.Empty);
        var (downBps, upBps) = includeNet ? ReadNetworkThroughput() : (0, 0);
        var (hasBat, batPct, batChg) = includeBattery ? ReadBatteryStatus() : (false, 0, false);
        var (hasAudio, volPct, muted) = includeAudio ? ReadAudioVolume() : (false, 0, false);
        var (wifiConn, ethConn, ssid, sig) = includeWifi ? ReadNetworkConnectionStatus() : (false, false, string.Empty, 0);
        var (btAvail, btCount) = includeBluetooth ? ReadBluetoothStatus() : (false, 0);

        return new SystemStatusSnapshot(
            cpu, ramPct, ramUsed, ramTotal,
            hasStorage, stUsed, stTotal, stFreePct, stTip,
            downBps, upBps,
            hasBat, batPct, batChg,
            hasAudio, volPct, muted,
            wifiConn, ethConn, ssid, sig,
            btAvail, btCount);
    }

    public static HashSet<string> GetRunningProcessNames()
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            foreach (var proc in Process.GetProcesses())
            {
                try
                {
                    if (!string.IsNullOrWhiteSpace(proc.ProcessName))
                    {
                        names.Add(proc.ProcessName);
                    }
                }
                catch { }
                finally
                {
                    proc.Dispose();
                }
            }
        }
        catch { }

        return names;
    }

    public bool SetAudioVolumePercent(int percent)
    {
        var clamped = Math.Clamp(percent, 0, 100);
        return WithAudioEndpointVolume(vol =>
        {
            var ctx = Guid.Empty;
            vol.SetMasterVolumeLevelScalar(clamped / 100f, ref ctx);
            if (clamped > 0)
            {
                vol.SetMute(false, ref ctx);
            }
            return true;
        }, fallback: false);
    }

    public bool ToggleAudioMute()
    {
        return WithAudioEndpointVolume(vol =>
        {
            vol.GetMute(out var muted);
            var ctx = Guid.Empty;
            vol.SetMute(!muted, ref ctx);
            return true;
        }, fallback: false);
    }

    public bool StepAudioVolume(int deltaPercent)
    {
        var (hasAudio, current, _) = ReadAudioVolume();
        if (!hasAudio) return false;
        return SetAudioVolumePercent(current + deltaPercent);
    }

    public static void OpenWindowsQuickSettings()
    {
        try
        {
            // Memicu panel Quick Settings bawaan Windows 11 (atau Action Center di Windows 10) lewat Win+A
            const byte vkLWin = 0x5B;
            const byte vkA = 0x41;
            const uint keyEventKeyUp = 0x0002;

            keybd_event(vkLWin, 0, 0, UIntPtr.Zero);
            keybd_event(vkA, 0, 0, UIntPtr.Zero);
            keybd_event(vkA, 0, keyEventKeyUp, UIntPtr.Zero);
            keybd_event(vkLWin, 0, keyEventKeyUp, UIntPtr.Zero);
        }
        catch { }
    }

    // Membuka atau menutup popup System Tray Overflow ("Show hidden icons" ^) bawaan Windows 10/11
    // Tetap bekerja mulus meskipun Hide Windows Taskbar aktif dengan menampilkan tray sementara lalu menyembunyikannya kembali
    public static void OpenWindowsSystemTrayOverflow(TaskbarVisibilityService? taskbarService = null)
    {
        _ = Task.Run(() =>
        {
            try
            {
                const byte vkLWin = 0x5B;
                const byte vkB = 0x42;
                const byte vkSpace = 0x20;
                const byte vkReturn = 0x0D;
                const byte vkEscape = 0x1B;
                const uint keyEventKeyUp = 0x0002;

                if (TaskbarVisibilityService.IsTrayOverflowVisible())
                {
                    keybd_event(vkEscape, 0, 0, UIntPtr.Zero);
                    keybd_event(vkEscape, 0, keyEventKeyUp, UIntPtr.Zero);
                    Thread.Sleep(60);
                    taskbarService?.EndTemporaryTrayReveal();
                    return;
                }

                if (taskbarService?.IsHiddenByAppDock == true)
                {
                    taskbarService.BeginTemporaryTrayReveal();
                    Thread.Sleep(110);
                }

                // Fokuskan chevron "Show hidden icons" via Win+B lalu buka dengan Space
                keybd_event(vkLWin, 0, 0, UIntPtr.Zero);
                keybd_event(vkB, 0, 0, UIntPtr.Zero);
                keybd_event(vkB, 0, keyEventKeyUp, UIntPtr.Zero);
                keybd_event(vkLWin, 0, keyEventKeyUp, UIntPtr.Zero);

                Thread.Sleep(100);

                keybd_event(vkSpace, 0, 0, UIntPtr.Zero);
                keybd_event(vkSpace, 0, keyEventKeyUp, UIntPtr.Zero);

                Thread.Sleep(140);

                // Fallback jika build Windows tertentu memerlukan Enter alih-alih Space
                if (!TaskbarVisibilityService.IsTrayOverflowVisible())
                {
                    keybd_event(vkReturn, 0, 0, UIntPtr.Zero);
                    keybd_event(vkReturn, 0, keyEventKeyUp, UIntPtr.Zero);
                }
            }
            catch { }
        });
    }

    public static void OpenSystemSettingsUri(string uri)
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = uri,
                UseShellExecute = true
            });
        }
        catch { }
    }

    public static void ExecuteSystemRestart()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "shutdown.exe",
                Arguments = "/r /t 0",
                UseShellExecute = false,
                CreateNoWindow = true
            });
        }
        catch { }
    }

    public static void ExecuteSystemShutdown()
    {
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = "shutdown.exe",
                Arguments = "/s /t 0",
                UseShellExecute = false,
                CreateNoWindow = true
            });
        }
        catch { }
    }

    public static string FormatSpeed(double bytesPerSec)
    {
        if (bytesPerSec < 1024)
        {
            return $"{Math.Round(bytesPerSec):0} B/s";
        }
        var kb = bytesPerSec / 1024.0;
        if (kb < 1024)
        {
            return $"{kb:0.0} KB/s";
        }
        var mb = kb / 1024.0;
        return $"{mb:0.1} MB/s";
    }

    public static string FormatStorageSummary(long usedBytes, long totalBytes, int freePercent)
    {
        if (totalBytes <= 0)
        {
            return "0/0 GB (0% free)";
        }

        const double gb = 1024.0 * 1024.0 * 1024.0;
        const double tb = gb * 1024.0;

        if (totalBytes >= tb)
        {
            var totalTb = totalBytes / tb;
            if (usedBytes >= tb)
            {
                var usedTb = usedBytes / tb;
                return $"{usedTb:0.1}/{totalTb:0.1} TB ({freePercent}% free)";
            }

            var usedGb = usedBytes / gb;
            return $"{usedGb:0}GB/{totalTb:0.1}TB ({freePercent}% free)";
        }

        var uGb = usedBytes / gb;
        var tGb = totalBytes / gb;
        return $"{uGb:0}/{tGb:0} GB ({freePercent}% free)";
    }

    private static (bool HasStorage, long UsedBytes, long TotalBytes, int FreePercent, string Tooltip) ReadStorageInfo()
    {
        long totalAll = 0;
        long freeAll = 0;
        var lines = new List<string>();

        try
        {
            foreach (var drive in DriveInfo.GetDrives())
            {
                if (drive.DriveType != DriveType.Fixed || !drive.IsReady) continue;
                var total = drive.TotalSize;
                if (total <= 0) continue;

                var free = Math.Clamp(drive.AvailableFreeSpace, 0, total);
                var used = Math.Max(0, total - free);
                var freePct = (int)Math.Clamp(Math.Round(free * 100.0 / total), 0, 100);

                totalAll += total;
                freeAll += free;

                var driveTag = drive.Name.TrimEnd('\\');
                var label = string.IsNullOrWhiteSpace(drive.VolumeLabel) ? string.Empty : $" [{drive.VolumeLabel}]";
                lines.Add($"{driveTag}{label}  {FormatStorageSummary(used, total, freePct)}");
            }
        }
        catch
        {
            return (false, 0, 0, 0, string.Empty);
        }

        if (totalAll <= 0)
        {
            return (false, 0, 0, 0, string.Empty);
        }

        var usedAll = Math.Max(0, totalAll - freeAll);
        var freePctAll = (int)Math.Clamp(Math.Round(freeAll * 100.0 / totalAll), 0, 100);
        var tooltip = "Fixed Drives (HDD/SSD/NVMe) — Click for Storage Settings\n" + string.Join("\n", lines);
        return (true, usedAll, totalAll, freePctAll, tooltip);
    }

    private double ReadCpuPercent()
    {
        if (!GetSystemTimes(out var idleFt, out var kernelFt, out var userFt))
        {
            return 0;
        }

        var idle = ToUInt64(idleFt);
        var kernel = ToUInt64(kernelFt);
        var user = ToUInt64(userFt);

        if (!_hasPrevCpuSample)
        {
            _prevIdleTime = idle;
            _prevKernelTime = kernel;
            _prevUserTime = user;
            _hasPrevCpuSample = true;
            return 0;
        }

        var idleDiff = idle >= _prevIdleTime ? idle - _prevIdleTime : 0;
        var kernelDiff = kernel >= _prevKernelTime ? kernel - _prevKernelTime : 0;
        var userDiff = user >= _prevUserTime ? user - _prevUserTime : 0;

        _prevIdleTime = idle;
        _prevKernelTime = kernel;
        _prevUserTime = user;

        var total = kernelDiff + userDiff;
        if (total == 0)
        {
            return 0;
        }

        var busy = total > idleDiff ? total - idleDiff : 0;
        return Math.Clamp((double)busy * 100.0 / total, 0, 100);
    }

    private static (double Percent, double UsedGb, double TotalGb) ReadMemoryInfo()
    {
        var mem = new MEMORYSTATUSEX { dwLength = (uint)Marshal.SizeOf<MEMORYSTATUSEX>() };
        if (!GlobalMemoryStatusEx(ref mem) || mem.ullTotalPhys == 0)
        {
            return (0, 0, 0);
        }

        var totalGb = mem.ullTotalPhys / (1024.0 * 1024.0 * 1024.0);
        var availGb = mem.ullAvailPhys / (1024.0 * 1024.0 * 1024.0);
        var usedGb = Math.Max(0, totalGb - availGb);
        var pct = Math.Clamp(mem.dwMemoryLoad, 0u, 100u);
        return (pct, usedGb, totalGb);
    }

    private (double DownBps, double UpBps) ReadNetworkThroughput()
    {
        long totalRx = 0;
        long totalTx = 0;

        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;

                var stats = ni.GetIPv4Statistics();
                totalRx += stats.BytesReceived;
                totalTx += stats.BytesSent;
            }
        }
        catch
        {
            return (0, 0);
        }

        var now = Environment.TickCount64;
        if (!_hasPrevNetSample)
        {
            _prevNetBytesReceived = totalRx;
            _prevNetBytesSent = totalTx;
            _prevNetTimestamp = now;
            _hasPrevNetSample = true;
            return (0, 0);
        }

        var elapsedSec = (now - _prevNetTimestamp) / 1000.0;
        if (elapsedSec <= 0.05)
        {
            return (0, 0);
        }

        var down = Math.Max(0, totalRx - _prevNetBytesReceived) / elapsedSec;
        var up = Math.Max(0, totalTx - _prevNetBytesSent) / elapsedSec;

        _prevNetBytesReceived = totalRx;
        _prevNetBytesSent = totalTx;
        _prevNetTimestamp = now;
        return (down, up);
    }

    private static (bool HasBattery, int Percent, bool IsCharging) ReadBatteryStatus()
    {
        if (!GetSystemPowerStatus(out var status))
        {
            return (false, 0, false);
        }

        // Flag 128 = No system battery; 255 = Unknown
        var hasBattery = (status.BatteryFlag & 128) == 0 && status.BatteryLifePercent <= 100;
        if (!hasBattery)
        {
            return (false, 0, false);
        }

        var isCharging = status.ACLineStatus == 1 || (status.BatteryFlag & 8) != 0;
        return (true, Math.Clamp((int)status.BatteryLifePercent, 0, 100), isCharging);
    }

    private (bool HasAudio, int Percent, bool IsMuted) ReadAudioVolume()
    {
        return WithAudioEndpointVolume(vol =>
        {
            vol.GetMasterVolumeLevelScalar(out var scalar);
            vol.GetMute(out var muted);
            return (true, Math.Clamp((int)Math.Round(scalar * 100f), 0, 100), muted);
        }, fallback: (false, 0, false));
    }

    private static T WithAudioEndpointVolume<T>(Func<IAudioEndpointVolume, T> action, T fallback)
    {
        object? enumeratorObj = null;
        IMMDevice? device = null;
        object? endpointObj = null;
        try
        {
            var type = Type.GetTypeFromCLSID(ClsidMmDeviceEnumerator);
            if (type is null) return fallback;

            enumeratorObj = Activator.CreateInstance(type);
            if (enumeratorObj is not IMMDeviceEnumerator enumerator) return fallback;

            // eRender = 0, eMultimedia = 1
            var hr = enumerator.GetDefaultAudioEndpoint(0, 1, out device);
            if (hr != 0 || device is null) return fallback;

            var iid = IidIAudioEndpointVolume;
            hr = device.Activate(ref iid, 23 /* CLSCTX_ALL */, IntPtr.Zero, out endpointObj);
            if (hr != 0 || endpointObj is not IAudioEndpointVolume endpointVolume) return fallback;

            return action(endpointVolume);
        }
        catch
        {
            return fallback;
        }
        finally
        {
            if (endpointObj is not null) { try { Marshal.ReleaseComObject(endpointObj); } catch { } }
            if (device is not null) { try { Marshal.ReleaseComObject(device); } catch { } }
            if (enumeratorObj is not null) { try { Marshal.ReleaseComObject(enumeratorObj); } catch { } }
        }
    }

    private static (bool WifiConnected, bool EthernetConnected, string Ssid, int Signal) ReadNetworkConnectionStatus()
    {
        var (wifiConn, ssid, sig) = TryReadWifiWlanApi();
        if (wifiConn)
        {
            return (true, false, ssid, sig);
        }

        // Fallback cek koneksi Ethernet aktif agar PC desktop tetap menampilkan status jaringan yang akurat
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211)
                {
                    return (true, false, "Wi-Fi", 100);
                }
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Ethernet or NetworkInterfaceType.GigabitEthernet or NetworkInterfaceType.FastEthernetT)
                {
                    return (false, true, "LAN", 100);
                }
            }
        }
        catch { }

        return (false, false, "Offline", 0);
    }

    private static (bool Connected, string Ssid, int Signal) TryReadWifiWlanApi()
    {
        var clientHandle = IntPtr.Zero;
        var ifaceListPtr = IntPtr.Zero;
        try
        {
            if (WlanOpenHandle(2, IntPtr.Zero, out _, out clientHandle) != 0)
            {
                return (false, string.Empty, 0);
            }

            if (WlanEnumInterfaces(clientHandle, IntPtr.Zero, out ifaceListPtr) != 0 || ifaceListPtr == IntPtr.Zero)
            {
                return (false, string.Empty, 0);
            }

            var count = Marshal.ReadInt32(ifaceListPtr, 0);
            var itemOffset = 8; // dwNumberOfItems (4) + dwIndex (4)
            var itemSize = Marshal.SizeOf<WLAN_INTERFACE_INFO>();

            for (var i = 0; i < count; i++)
            {
                var info = Marshal.PtrToStructure<WLAN_INTERFACE_INFO>(ifaceListPtr + itemOffset + i * itemSize);
                if (info.isState != 1) // 1 = wlan_interface_state_connected
                {
                    continue;
                }

                var guid = info.InterfaceGuid;
                var dataPtr = IntPtr.Zero;
                try
                {
                    // 7 = wlan_intf_opcode_current_connection
                    if (WlanQueryInterface(clientHandle, ref guid, 7, IntPtr.Zero, out _, out dataPtr, out _) == 0 &&
                        dataPtr != IntPtr.Zero)
                    {
                        var conn = Marshal.PtrToStructure<WLAN_CONNECTION_ATTRIBUTES>(dataPtr);
                        var ssidLen = (int)Math.Min(conn.wlanAssociationAttributes.dot11Ssid.uSSIDLength, 32u);
                        var ssid = ssidLen > 0
                            ? Encoding.UTF8.GetString(conn.wlanAssociationAttributes.dot11Ssid.ucSSID, 0, ssidLen).Trim()
                            : conn.strProfileName?.Trim() ?? "Wi-Fi";
                        var signal = (int)Math.Clamp(conn.wlanAssociationAttributes.wlanSignalQuality, 0u, 100u);
                        return (true, string.IsNullOrWhiteSpace(ssid) ? "Wi-Fi" : ssid, signal);
                    }
                }
                finally
                {
                    if (dataPtr != IntPtr.Zero) WlanFreeMemory(dataPtr);
                }
            }
        }
        catch
        {
            // Layanan WLAN AutoConfig mungkin tidak aktif di desktop PC
        }
        finally
        {
            if (ifaceListPtr != IntPtr.Zero) { try { WlanFreeMemory(ifaceListPtr); } catch { } }
            if (clientHandle != IntPtr.Zero) { try { WlanCloseHandle(clientHandle, IntPtr.Zero); } catch { } }
        }

        return (false, string.Empty, 0);
    }

    private static (bool Available, int ConnectedCount) ReadBluetoothStatus()
    {
        var findRadioHandle = IntPtr.Zero;
        var radioHandle = IntPtr.Zero;
        try
        {
            var radioParams = new BLUETOOTH_FIND_RADIO_PARAMS { dwSize = (uint)Marshal.SizeOf<BLUETOOTH_FIND_RADIO_PARAMS>() };
            findRadioHandle = BluetoothFindFirstRadio(ref radioParams, out radioHandle);
            if (findRadioHandle == IntPtr.Zero)
            {
                return (false, 0);
            }

            var connectedCount = 0;
            var searchParams = new BLUETOOTH_DEVICE_SEARCH_PARAMS
            {
                dwSize = (uint)Marshal.SizeOf<BLUETOOTH_DEVICE_SEARCH_PARAMS>(),
                fReturnAuthenticated = false,
                fReturnRemembered = false,
                fReturnUnknown = false,
                fReturnConnected = true,
                fIssueInquiry = false,
                cTimeoutMultiplier = 0,
                hRadio = radioHandle
            };

            var devInfo = new BLUETOOTH_DEVICE_INFO { dwSize = (uint)Marshal.SizeOf<BLUETOOTH_DEVICE_INFO>() };
            var devFindHandle = BluetoothFindFirstDevice(ref searchParams, ref devInfo);
            if (devFindHandle != IntPtr.Zero)
            {
                try
                {
                    do
                    {
                        if (devInfo.fConnected)
                        {
                            connectedCount++;
                        }
                    } while (BluetoothFindNextDevice(devFindHandle, ref devInfo));
                }
                finally
                {
                    BluetoothFindDeviceClose(devFindHandle);
                }
            }

            return (true, connectedCount);
        }
        catch
        {
            return (false, 0);
        }
        finally
        {
            if (radioHandle != IntPtr.Zero) { try { CloseHandle(radioHandle); } catch { } }
            if (findRadioHandle != IntPtr.Zero) { try { BluetoothFindRadioClose(findRadioHandle); } catch { } }
        }
    }

    private static ulong ToUInt64(FILETIME ft) => ((ulong)ft.dwHighDateTime << 32) | ft.dwLowDateTime;

    // ==================== WIN32 & COM INTEROP ====================

    [StructLayout(LayoutKind.Sequential)]
    private struct FILETIME
    {
        public uint dwLowDateTime;
        public uint dwHighDateTime;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MEMORYSTATUSEX
    {
        public uint dwLength;
        public uint dwMemoryLoad;
        public ulong ullTotalPhys;
        public ulong ullAvailPhys;
        public ulong ullTotalPageFile;
        public ulong ullAvailPageFile;
        public ulong ullTotalVirtual;
        public ulong ullAvailVirtual;
        public ulong ullAvailExtendedVirtual;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEM_POWER_STATUS
    {
        public byte ACLineStatus;
        public byte BatteryFlag;
        public byte BatteryLifePercent;
        public byte SystemStatusFlag;
        public int BatteryLifeTime;
        public int BatteryFullLifeTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WLAN_INTERFACE_INFO
    {
        public Guid InterfaceGuid;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strInterfaceDescription;
        public int isState;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DOT11_SSID
    {
        public uint uSSIDLength;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)]
        public byte[] ucSSID;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WLAN_ASSOCIATION_ATTRIBUTES
    {
        public DOT11_SSID dot11Ssid;
        public int dot11BssType;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 6)]
        public byte[] dot11Bssid;
        public int dot11PhyType;
        public uint uDot11PhyIndex;
        public uint wlanSignalQuality;
        public uint ulRxRate;
        public uint ulTxRate;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WLAN_CONNECTION_ATTRIBUTES
    {
        public int isState;
        public int wlanConnectionMode;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strProfileName;
        public WLAN_ASSOCIATION_ATTRIBUTES wlanAssociationAttributes;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BLUETOOTH_FIND_RADIO_PARAMS
    {
        public uint dwSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BLUETOOTH_DEVICE_SEARCH_PARAMS
    {
        public uint dwSize;
        [MarshalAs(UnmanagedType.Bool)] public bool fReturnAuthenticated;
        [MarshalAs(UnmanagedType.Bool)] public bool fReturnRemembered;
        [MarshalAs(UnmanagedType.Bool)] public bool fReturnUnknown;
        [MarshalAs(UnmanagedType.Bool)] public bool fReturnConnected;
        [MarshalAs(UnmanagedType.Bool)] public bool fIssueInquiry;
        public byte cTimeoutMultiplier;
        public IntPtr hRadio;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SYSTEMTIME
    {
        public ushort wYear, wMonth, wDayOfWeek, wDay, wHour, wMinute, wSecond, wMilliseconds;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct BLUETOOTH_DEVICE_INFO
    {
        public uint dwSize;
        public ulong Address;
        public uint ulClassofDevice;
        [MarshalAs(UnmanagedType.Bool)] public bool fConnected;
        [MarshalAs(UnmanagedType.Bool)] public bool fRemembered;
        [MarshalAs(UnmanagedType.Bool)] public bool fAuthenticated;
        public SYSTEMTIME stLastSeen;
        public SYSTEMTIME stLastUsed;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 248)]
        public string szName;
    }

    [ComImport]
    [Guid("A95664D2-9614-4F35-A746-DE8DB63617E6")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDeviceEnumerator
    {
        int EnumAudioEndpoints(int dataFlow, int dwStateMask, out IntPtr ppDevices);
        int GetDefaultAudioEndpoint(int dataFlow, int role, out IMMDevice ppEndpoint);
    }

    [ComImport]
    [Guid("D666063F-1587-4E43-81F1-B948E807363F")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IMMDevice
    {
        int Activate(ref Guid iid, int dwClsCtx, IntPtr pActivationParams, [MarshalAs(UnmanagedType.IUnknown)] out object ppInterface);
    }

    [ComImport]
    [Guid("5CDF2C82-841E-4546-9722-0CF74078229A")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAudioEndpointVolume
    {
        int RegisterControlChangeNotify(IntPtr pNotify);
        int UnregisterControlChangeNotify(IntPtr pNotify);
        int GetChannelCount(out uint pnChannelCount);
        int SetMasterVolumeLevel(float fLevelDB, ref Guid pguidEventContext);
        int SetMasterVolumeLevelScalar(float fLevel, ref Guid pguidEventContext);
        int GetMasterVolumeLevel(out float pfLevelDB);
        int GetMasterVolumeLevelScalar(out float pfLevel);
        int SetChannelVolumeLevel(uint nChannel, float fLevelDB, ref Guid pguidEventContext);
        int SetChannelVolumeLevelScalar(uint nChannel, float fLevel, ref Guid pguidEventContext);
        int GetChannelVolumeLevel(uint nChannel, out float pfLevelDB);
        int GetChannelVolumeLevelScalar(uint nChannel, out float pfLevel);
        int SetMute([MarshalAs(UnmanagedType.Bool)] bool bMute, ref Guid pguidEventContext);
        int GetMute([MarshalAs(UnmanagedType.Bool)] out bool pbMute);
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemTimes(out FILETIME lpIdleTime, out FILETIME lpKernelTime, out FILETIME lpUserTime);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GlobalMemoryStatusEx(ref MEMORYSTATUSEX lpBuffer);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetSystemPowerStatus(out SYSTEM_POWER_STATUS lpSystemPowerStatus);

    [DllImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool CloseHandle(IntPtr hObject);

    [DllImport("user32.dll")]
    private static extern void keybd_event(byte bVk, byte bScan, uint dwFlags, UIntPtr dwExtraInfo);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanOpenHandle(uint dwClientVersion, IntPtr pReserved, out uint pdwNegotiatedVersion, out IntPtr phClientHandle);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanCloseHandle(IntPtr hClientHandle, IntPtr pReserved);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanEnumInterfaces(IntPtr hClientHandle, IntPtr pReserved, out IntPtr ppInterfaceList);

    [DllImport("wlanapi.dll")]
    private static extern uint WlanQueryInterface(IntPtr hClientHandle, ref Guid pInterfaceGuid, int opCode, IntPtr pReserved, out uint pdwDataSize, out IntPtr ppData, out int pWlanOpcodeValueType);

    [DllImport("wlanapi.dll")]
    private static extern void WlanFreeMemory(IntPtr pMemory);

    [DllImport("BluetoothAPIs.dll", SetLastError = true)]
    private static extern IntPtr BluetoothFindFirstRadio(ref BLUETOOTH_FIND_RADIO_PARAMS pbtfrp, out IntPtr phRadio);

    [DllImport("BluetoothAPIs.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BluetoothFindRadioClose(IntPtr hFind);

    [DllImport("BluetoothAPIs.dll", SetLastError = true)]
    private static extern IntPtr BluetoothFindFirstDevice(ref BLUETOOTH_DEVICE_SEARCH_PARAMS pbtsp, ref BLUETOOTH_DEVICE_INFO pbtdi);

    [DllImport("BluetoothAPIs.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BluetoothFindNextDevice(IntPtr hFind, ref BLUETOOTH_DEVICE_INFO pbtdi);

    [DllImport("BluetoothAPIs.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool BluetoothFindDeviceClose(IntPtr hFind);
}
