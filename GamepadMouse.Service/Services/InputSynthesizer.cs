using System.Runtime.InteropServices;
using GamepadMouse.Service.Models;
using GamepadMouse.Service.Native;

namespace GamepadMouse.Service.Services;

/// <summary>
/// user32.dll SendInput üzerinden fare hareketi, kaydırma, tıklama ve klavye tuşlarını üretir.
/// Basılı tutulan tüm tuşları takip eder ve güvenli bırakma (ReleaseAll) sağlar.
/// </summary>
public sealed class InputSynthesizer
{
    private static readonly int InputSize = Marshal.SizeOf<Win32Native.INPUT>();

    private readonly HashSet<ButtonAction> _heldActions = new();
    private readonly HashSet<ushort> _heldArrowKeys = new();

    /// <summary>
    /// Fare imlecini bağıl piksel miktarı kadar hareket ettirir.
    /// </summary>
    public void MoveMouseRelative(int dx, int dy)
    {
        if (dx == 0 && dy == 0)
        {
            return;
        }

        SendMouseInput(dx, dy, 0, Win32Native.MOUSEEVENTF_MOVE);
    }

    /// <summary>
    /// Dikey fare tekerleği kaydırması gönderir (pozitif = yukarı, negatif = aşağı).
    /// </summary>
    public void ScrollVertical(int wheelDelta)
    {
        if (wheelDelta == 0)
        {
            return;
        }

        SendMouseInput(0, 0, unchecked((uint)wheelDelta), Win32Native.MOUSEEVENTF_WHEEL);
    }

    /// <summary>
    /// Yatay fare tekerleği kaydırması gönderir (pozitif = sağa, negatif = sola).
    /// </summary>
    public void ScrollHorizontal(int wheelDelta)
    {
        if (wheelDelta == 0)
        {
            return;
        }

        SendMouseInput(0, 0, unchecked((uint)wheelDelta), Win32Native.MOUSEEVENTF_HWHEEL);
    }

    /// <summary>
    /// Bir tuş eyleminin basılı veya bırakılmış durumunu uygular (sürükleme dahil).
    /// </summary>
    public void SetActionState(ButtonAction action, bool pressed)
    {
        if (action == ButtonAction.None)
        {
            return;
        }

        if (pressed)
        {
            if (_heldActions.Add(action))
            {
                EmitAction(action, isDown: true);
            }
        }
        else
        {
            if (_heldActions.Remove(action))
            {
                EmitAction(action, isDown: false);
            }
        }
    }

    /// <summary>
    /// D-Pad için Windows ok tuşlarının basılı/bırakılmış durumunu uygular.
    /// </summary>
    public void SetArrowKeyState(ushort virtualKey, bool pressed)
    {
        if (pressed)
        {
            if (_heldArrowKeys.Add(virtualKey))
            {
                SendKeyInput(virtualKey, isDown: true, isExtended: true);
            }
        }
        else
        {
            if (_heldArrowKeys.Remove(virtualKey))
            {
                SendKeyInput(virtualKey, isDown: false, isExtended: true);
            }
        }
    }

    /// <summary>
    /// Basılı kalmış tüm ok tuşlarını serbest bırakır.
    /// </summary>
    public void ReleaseArrowKeys()
    {
        if (_heldArrowKeys.Count > 0)
        {
            foreach (ushort vk in _heldArrowKeys.ToArray())
            {
                SendKeyInput(vk, isDown: false, isExtended: true);
            }
            _heldArrowKeys.Clear();
        }
    }

    /// <summary>
    /// Basılı kalmış tüm fare tuşlarını ve ok tuşlarını serbest bırakır.
    /// Devre dışı bırakma, kol kopması veya Game Bar odak geçişinde takılı kalmayı önler.
    /// </summary>
    public void ReleaseAll()
    {
        if (_heldActions.Count > 0)
        {
            foreach (ButtonAction action in _heldActions.ToArray())
            {
                EmitAction(action, isDown: false);
            }
            _heldActions.Clear();
        }

        ReleaseArrowKeys();
    }

    private static void EmitAction(ButtonAction action, bool isDown)
    {
        switch (action)
        {
            case ButtonAction.LeftClick:
                SendMouseInput(0, 0, 0, isDown ? Win32Native.MOUSEEVENTF_LEFTDOWN : Win32Native.MOUSEEVENTF_LEFTUP);
                break;

            case ButtonAction.RightClick:
                SendMouseInput(0, 0, 0, isDown ? Win32Native.MOUSEEVENTF_RIGHTDOWN : Win32Native.MOUSEEVENTF_RIGHTUP);
                break;

            case ButtonAction.MiddleClick:
                SendMouseInput(0, 0, 0, isDown ? Win32Native.MOUSEEVENTF_MIDDLEDOWN : Win32Native.MOUSEEVENTF_MIDDLEUP);
                break;

            case ButtonAction.BrowserBack:
                SendMouseInput(0, 0, Win32Native.XBUTTON1, isDown ? Win32Native.MOUSEEVENTF_XDOWN : Win32Native.MOUSEEVENTF_XUP);
                break;

            case ButtonAction.BrowserForward:
                SendMouseInput(0, 0, Win32Native.XBUTTON2, isDown ? Win32Native.MOUSEEVENTF_XDOWN : Win32Native.MOUSEEVENTF_XUP);
                break;

            case ButtonAction.Enter:
                SendKeyInput(Win32Native.VK_RETURN, isDown, isExtended: false);
                break;

            case ButtonAction.Escape:
                SendKeyInput(Win32Native.VK_ESCAPE, isDown, isExtended: false);
                break;

            case ButtonAction.Space:
                SendKeyInput(Win32Native.VK_SPACE, isDown, isExtended: false);
                break;
        }
    }

    private static void SendMouseInput(int dx, int dy, uint mouseData, uint dwFlags)
    {
        var inputs = new Win32Native.INPUT[1];
        inputs[0].type = Win32Native.INPUT_MOUSE;
        inputs[0].u.mi = new Win32Native.MOUSEINPUT
        {
            dx = dx,
            dy = dy,
            mouseData = mouseData,
            dwFlags = dwFlags,
            time = 0,
            dwExtraInfo = IntPtr.Zero
        };

        _ = Win32Native.SendInput(1, inputs, InputSize);
    }

    private static void SendKeyInput(ushort vk, bool isDown, bool isExtended)
    {
        uint flags = isExtended ? Win32Native.KEYEVENTF_EXTENDEDKEY : 0;
        if (!isDown)
        {
            flags |= Win32Native.KEYEVENTF_KEYUP;
        }

        ushort scanCode = (ushort)Win32Native.MapVirtualKey(vk, 0);

        var inputs = new Win32Native.INPUT[1];
        inputs[0].type = Win32Native.INPUT_KEYBOARD;
        inputs[0].u.ki = new Win32Native.KEYBDINPUT
        {
            wVk = vk,
            wScan = scanCode,
            dwFlags = flags,
            time = 0,
            dwExtraInfo = IntPtr.Zero
        };

        _ = Win32Native.SendInput(1, inputs, InputSize);
    }
}
