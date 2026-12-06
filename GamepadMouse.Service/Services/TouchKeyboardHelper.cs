using System.Diagnostics;
using System.Runtime.InteropServices;

namespace GamepadMouse.Service.Services;

/// <summary>
/// Windows 10/11 Dokunmatik / Gamepad Ekran Klavyesini (TabTip / TextInputHost)
/// resmi COM arayüzleriyle (ITipInvocation & IFrameworkInputPane) açar ve açık olup olmadığını algılar.
/// </summary>
public static class TouchKeyboardHelper
{
    private const int DWMWA_CLOAKED = 14;
    private static readonly string TabTipPath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.CommonProgramFiles),
        "microsoft shared",
        "ink",
        "TabTip.exe");

    /// <summary>
    /// Windows 11 dokunmatik/gamepad ekran klavyesini STA iş parçacığında güvenle açar veya kapatır.
    /// </summary>
    public static void ToggleAsync()
    {
        var t = new Thread(Toggle)
        {
            Name = "TouchKeyboardToggle",
            IsBackground = true
        };
        t.SetApartmentState(ApartmentState.STA);
        t.Start();
    }

    /// <summary>
    /// Windows 11 dokunmatik/gamepad ekran klavyesini açar veya kapatır.
    /// </summary>
    public static void Toggle()
    {
        try
        {
            if (TryInvokeTipToggle())
            {
                return;
            }

            // TabTip servisi henüz uyanmadıysa başlatıp ardından tekrar dene
            if (File.Exists(TabTipPath))
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = TabTipPath,
                    UseShellExecute = true
                });
                Thread.Sleep(250);
                _ = TryInvokeTipToggle();
            }
        }
        catch
        {
            // Klavye başlatma hatalarında servis çökmesin
        }
    }

    /// <summary>
    /// Windows dokunmatik/gamepad ekran klavyesi veya klasik Ekran Klavyesi (OSK)
    /// şu anda ekranda görünür durumdaysa true döner.
    /// </summary>
    public static bool IsKeyboardOpen()
    {
        // 1) Resmi Windows kabuk API'si: IFrameworkInputPane.Location
        if (IsFrameworkInputPaneVisible())
        {
            return true;
        }

        // 2) Klasik Ekran Klavyesi (osk.exe) kontrolü
        IntPtr oskHwnd = FindWindow("OSKMainClass", null);
        if (oskHwnd != IntPtr.Zero && IsWindowVisible(oskHwnd))
        {
            return true;
        }

        // 3) Windows 11 TextInputHost görünür ve cloaked olmayan pencere kontrolü (yedek)
        return IsTextInputHostWindowVisible();
    }

    private static bool TryInvokeTipToggle()
    {
        object? comObj = null;
        try
        {
            var type = Type.GetTypeFromCLSID(new Guid("4CE576FA-83DC-4F88-951C-9D0782B4E376"));
            if (type is null)
            {
                return false;
            }

            comObj = Activator.CreateInstance(type);
            if (comObj is ITipInvocation tip)
            {
                tip.Toggle(GetDesktopWindow());
                return true;
            }

            return false;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (comObj is not null && Marshal.IsComObject(comObj))
            {
                Marshal.ReleaseComObject(comObj);
            }
        }
    }

    private static bool IsFrameworkInputPaneVisible()
    {
        object? comObj = null;
        try
        {
            var type = Type.GetTypeFromCLSID(new Guid("D5120AA3-46BA-44C5-822D-CA8092C1FC72"));
            if (type is null)
            {
                return false;
            }

            comObj = Activator.CreateInstance(type);
            if (comObj is IFrameworkInputPane pane)
            {
                int hr = pane.Location(out RECT rect);
                if (hr == 0)
                {
                    int w = rect.Right - rect.Left;
                    int h = rect.Bottom - rect.Top;
                    return w >= 150 && h >= 80;
                }
            }

            return false;
        }
        catch
        {
            return false;
        }
        finally
        {
            if (comObj is not null && Marshal.IsComObject(comObj))
            {
                Marshal.ReleaseComObject(comObj);
            }
        }
    }

    private static bool IsTextInputHostWindowVisible()
    {
        uint[]? textInputPids = null;
        try
        {
            Process[] procs = Process.GetProcessesByName("TextInputHost");
            if (procs.Length == 0)
            {
                return false;
            }

            textInputPids = new uint[procs.Length];
            for (int i = 0; i < procs.Length; i++)
            {
                textInputPids[i] = (uint)procs[i].Id;
                procs[i].Dispose();
            }
        }
        catch
        {
            return false;
        }

        bool foundVisible = false;
        EnumWindows((hwnd, lParam) =>
        {
            if (!IsWindowVisible(hwnd))
            {
                return true;
            }

            _ = GetWindowThreadProcessId(hwnd, out uint pid);
            if (Array.IndexOf(textInputPids, pid) < 0)
            {
                return true;
            }

            // Windows 11'de gizli UWP/XAML pencereler DWMWA_CLOAKED != 0 olur
            if (DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out int cloaked, sizeof(int)) == 0 && cloaked != 0)
            {
                return true;
            }

            if (GetWindowRect(hwnd, out RECT rc))
            {
                int w = rc.Right - rc.Left;
                int h = rc.Bottom - rc.Top;
                // Gerçek klavye penceresi anlamlı boyuttadır (küçük ipucu/0x0 gizli pencereleri ele)
                if (w >= 250 && h >= 120)
                {
                    foundVisible = true;
                    return false;
                }
            }

            return true;
        }, IntPtr.Zero);

        return foundVisible;
    }

    [ComImport]
    [Guid("37C994E7-432B-4834-A2F7-DCE1F13B834B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITipInvocation
    {
        void Toggle(IntPtr hwnd);
    }

    [ComImport]
    [Guid("5752238B-24F0-495A-82F1-2FD593056796")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFrameworkInputPane
    {
        [PreserveSig]
        int Advise(IntPtr pWindow, IntPtr pHandler, out uint pdwCookie);

        [PreserveSig]
        int AdviseWithHWND(IntPtr hwnd, IntPtr pHandler, out uint pdwCookie);

        [PreserveSig]
        int Unadvise(uint dwCookie);

        [PreserveSig]
        int Location(out RECT prcInputPaneScreenLocation);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    private delegate bool EnumWindowsProc(IntPtr hWnd, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDesktopWindow();

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string? lpClassName, string? lpWindowName);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool EnumWindows(EnumWindowsProc lpEnumFunc, IntPtr lParam);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hWnd, out RECT lpRect);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(IntPtr hwnd, int dwAttribute, out int pvAttribute, int cbAttribute);
}
