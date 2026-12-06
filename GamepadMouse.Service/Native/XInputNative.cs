using System.Runtime.InteropServices;

namespace GamepadMouse.Service.Native;

/// <summary>
/// XInput gamepad tuş bayrakları (Win32 XINPUT_GAMEPAD_* sabitleri).
/// </summary>
[Flags]
public enum XInputButtons : ushort
{
    None = 0x0000,
    DPadUp = 0x0001,
    DPadDown = 0x0002,
    DPadLeft = 0x0004,
    DPadRight = 0x0008,
    Start = 0x0010,
    Back = 0x0020,
    LeftThumb = 0x0040,
    RightThumb = 0x0080,
    LeftShoulder = 0x0100,
    RightShoulder = 0x0200,
    A = 0x1000,
    B = 0x2000,
    X = 0x4000,
    Y = 0x8000
}

/// <summary>
/// XInput gamepad anlık giriş verisi (XINPUT_GAMEPAD).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct XInputGamepad
{
    public ushort wButtons;
    public byte bLeftTrigger;
    public byte bRightTrigger;
    public short sThumbLX;
    public short sThumbLY;
    public short sThumbRX;
    public short sThumbRY;

    public readonly bool HasButton(XInputButtons button)
        => ((XInputButtons)wButtons & button) == button;
}

/// <summary>
/// XInput durum paketi (XINPUT_STATE).
/// </summary>
[StructLayout(LayoutKind.Sequential)]
public struct XInputState
{
    public uint dwPacketNumber;
    public XInputGamepad Gamepad;
}

/// <summary>
/// XInput DLL'lerini (xinput1_4 -> xinput1_3 -> xinput9_1_0) otomatik fallback ile yükleyen P/Invoke sarmalayıcısı.
/// </summary>
public static class XInputNative
{
    public const int MaxControllers = 4;
    private const uint ErrorSuccess = 0;

    [UnmanagedFunctionPointer(CallingConvention.StdCall)]
    private delegate uint XInputGetStateDelegate(uint dwUserIndex, out XInputState pState);

    private static readonly XInputGetStateDelegate? GetStateFunc;

    static XInputNative()
    {
        string[] dllCandidates = { "xinput1_4.dll", "xinput1_3.dll", "xinput9_1_0.dll" };

        foreach (string dllName in dllCandidates)
        {
            if (NativeLibrary.TryLoad(dllName, out IntPtr handle) &&
                NativeLibrary.TryGetExport(handle, "XInputGetState", out IntPtr exportPtr))
            {
                GetStateFunc = Marshal.GetDelegateForFunctionPointer<XInputGetStateDelegate>(exportPtr);
                break;
            }
        }
    }

    /// <summary>
    /// Sistemde kullanılabilir bir XInput DLL'i yüklenebildiyse true döner.
    /// </summary>
    public static bool IsAvailable => GetStateFunc is not null;

    /// <summary>
    /// Belirtilen XInput portundaki (0-3) gamepad durumunu okur.
    /// Gamepad bağlı değilse veya koptuysa hata fırlatmaz, false döner.
    /// </summary>
    public static bool TryGetState(int userIndex, out XInputState state)
    {
        state = default;
        if (GetStateFunc is null || userIndex < 0 || userIndex >= MaxControllers)
        {
            return false;
        }

        try
        {
            return GetStateFunc((uint)userIndex, out state) == ErrorSuccess;
        }
        catch
        {
            return false;
        }
    }
}
