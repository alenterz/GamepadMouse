using System.Diagnostics;
using GamepadMouse.Service.Models;
using GamepadMouse.Service.Native;
using Microsoft.Win32;

namespace GamepadMouse.Service.Services;

/// <summary>
/// 120 Hz zaman normalizasyonlu gamepad -> fare dönüştürme motoru.
/// Kapalıyken yüksek frekanslı döngüyü tamamen durdurur ve CPU tüketimini sıfıra yaklaştırır.
/// </summary>
public sealed class GamepadMouseEngine : IDisposable
{
    private const double TargetHz = 120.0;
    private const double TargetFrameMs = 1000.0 / TargetHz;
    private const double MaxDeltaSeconds = 0.05;
    private const byte TriggerThreshold = 30;
    private const double BaseScrollUnitsPerSec = 1440.0; // 12 * WHEEL_DELTA (120)

    private readonly SettingsStore _settingsStore;
    private readonly InputSynthesizer _input = new();
    private readonly object _stateLock = new();
    private readonly ManualResetEventSlim _wakeEvent = new(false);
    private readonly CancellationTokenSource _cts = new();
    private readonly Thread _workerThread;

    private AppSettings _settings;
    private bool _enabled;
    private bool _widgetReportsGameBarFocus;
    private bool _gameBarPaused;
    private bool _keyboardPaused;
    private bool _gamepadConnected;
    private int _activeGamepadIndex = -1;
    private int[] _connectedSlots = Array.Empty<int>();
    private string _speedMode = "Normal";

    // Alt-piksel (sub-pixel) birikim sayaçları
    private double _cursorAccumX;
    private double _cursorAccumY;
    private double _scrollAccumX;
    private double _scrollAccumY;

    // Start + Back ve Ekran Klavyesi kısayolu tekrar tetiklenmesin diye mandal (latch)
    private bool _startBackLatched;
    private bool _keyboardToggleLatched;

    // Yüksek çözünürlüklü sistem zamanlayıcısı durumu
    private bool _highResTimerActive;

    // Game Bar, Windows XAML kabuk penceresi ve Ekran Klavyesi ön plan kontrolü (50 ms önbellekli)
    private long _lastForegroundCheckTicks;
    private bool _foregroundIsGameBar;
    private bool _foregroundHandlesNativeGamepadNav;
    private bool _keyboardOpenCached;
    private readonly bool _windowsNativeGamepadNavDisabled;

    private static readonly HashSet<string> NativeGamepadWindowClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "TopLevelWindowForOverflowXamlIsland",
        "XamlExplorerHostIslandWindow",
        "ControlCenterWindow",
        "Windows.UI.Core.CoreWindow",
        "ApplicationFrameWindow"
    };

    private static readonly HashSet<string> NativeGamepadProcessNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "ShellExperienceHost",
        "StartMenuExperienceHost",
        "SearchHost",
        "ApplicationFrameHost",
        "SystemSettings",
        "TextInputHost"
    };

    // Ayarlar değiştiğinde basılı kalabilecek tuşları sıfırlamak için bayrak
    private int _releaseRequested;

    public event Action? StateChanged;

    public GamepadMouseEngine(SettingsStore settingsStore)
    {
        _settingsStore = settingsStore;
        _settings = _settingsStore.Load();
        _windowsNativeGamepadNavDisabled = IsWindowsNativeGamepadNavDisabled();

        _workerThread = new Thread(WorkerLoop)
        {
            Name = "GamepadMouseEngine-120Hz",
            IsBackground = true
        };
        _workerThread.SetApartmentState(ApartmentState.STA);
        _workerThread.Start();
    }

    public bool Enabled
    {
        get { lock (_stateLock) return _enabled; }
    }

    public void SetEnabled(bool enabled)
    {
        bool changed;
        lock (_stateLock)
        {
            changed = _enabled != enabled;
            _enabled = enabled;
        }

        if (changed)
        {
            _wakeEvent.Set();
            StateChanged?.Invoke();
        }
    }

    public void ToggleEnabled()
    {
        lock (_stateLock)
        {
            _enabled = !_enabled;
        }

        _wakeEvent.Set();
        StateChanged?.Invoke();
    }

    public void SetGameBarFocus(bool focused)
    {
        bool changed;
        lock (_stateLock)
        {
            changed = _widgetReportsGameBarFocus != focused;
            _widgetReportsGameBarFocus = focused;
        }

        if (changed)
        {
            _wakeEvent.Set();
            StateChanged?.Invoke();
        }
    }

    public AppSettings UpdateSettings(AppSettings newSettings)
    {
        AppSettings saved = _settingsStore.Save(newSettings);
        lock (_stateLock)
        {
            _settings = saved;
        }

        Interlocked.Exchange(ref _releaseRequested, 1);
        _wakeEvent.Set();
        StateChanged?.Invoke();
        return saved.Clone();
    }

    public IpcStatus GetStatus()
    {
        // Kapalıyken dahi widget açıldığında bağlı kolları tek seferlik tazelemek için hafif tarama
        int[] slots = ScanConnectedSlots();

        lock (_stateLock)
        {
            _connectedSlots = slots;
            if (!_enabled)
            {
                int selected = ResolveGamepadSlot(_settings.GamepadIndex, slots);
                _activeGamepadIndex = selected;
                _gamepadConnected = selected >= 0;
            }

            return new IpcStatus
            {
                Enabled = _enabled,
                GamepadConnected = _gamepadConnected,
                ActiveGamepadIndex = _activeGamepadIndex,
                ConnectedSlots = (int[])_connectedSlots.Clone(),
                GameBarPaused = _gameBarPaused,
                KeyboardPaused = _keyboardPaused,
                SpeedMode = _speedMode,
                Settings = _settings.Clone()
            };
        }
    }

    private void WorkerLoop()
    {
        CancellationToken ct = _cts.Token;
        var stopwatch = Stopwatch.StartNew();
        long lastFrameTicks = stopwatch.ElapsedTicks;
        double tickFrequency = Stopwatch.Frequency;

        try
        {
            while (!ct.IsCancellationRequested)
            {
                AppSettings settings;
                bool enabled;
                bool widgetFocused;

                lock (_stateLock)
                {
                    settings = _settings;
                    enabled = _enabled;
                    widgetFocused = _widgetReportsGameBarFocus;
                }

                // 1) KAPALI MOD: Fare işleme tamamen durur, CPU tüketimi sıfıra yakındır.
                if (!enabled)
                {
                    SetGameBarPausedState(false);
                    SetKeyboardPausedState(false);
                    ResetActiveState();

                    if (!settings.StartBackToggleWhenDisabled)
                    {
                        // Sıfır yoklama modu: yalnızca widget/tray uyandırana kadar uyur (%0 CPU).
                        _wakeEvent.Reset();
                        _wakeEvent.Wait(ct);
                    }
                    else
                    {
                        // Start + Back ile uyanma açıksa 200 ms'de bir yalnızca tuş bitmask'i kontrol edilir.
                        _wakeEvent.Reset();
                        _wakeEvent.Wait(200, ct);

                        if (!ct.IsCancellationRequested && CheckStartBackWhileDisabled(settings.GamepadIndex))
                        {
                            SetEnabled(true);
                        }
                    }

                    lastFrameTicks = stopwatch.ElapsedTicks;
                    continue;
                }

                // 2) ÖN PLAN PENCERE ANALİZİ (Game Bar + Ekran Klavyesi + Yerel XAML Gamepad Gezinmesi)
                RefreshForegroundWindowCached(stopwatch.ElapsedTicks, tickFrequency, settings.AutoPauseOnKeyboard);

                bool shouldPauseForGameBar = settings.AutoPauseInGameBar && (widgetFocused || _foregroundIsGameBar);

                if (shouldPauseForGameBar)
                {
                    SetGameBarPausedState(true);
                    SetKeyboardPausedState(false);
                    ResetActiveState();
                    _wakeEvent.Reset();
                    _wakeEvent.Wait(100, ct);
                    lastFrameTicks = stopwatch.ElapsedTicks;
                    continue;
                }
                else
                {
                    SetGameBarPausedState(false);
                }

                // 2.5) EKRAN KLAVYESİ AÇIKKEN OTOMATİK DURAKLATMA
                bool shouldPauseForKeyboard = settings.AutoPauseOnKeyboard && _keyboardOpenCached;
                if (shouldPauseForKeyboard)
                {
                    SetKeyboardPausedState(true);
                    ResetActiveState();

                    // Klavye açıkken de Start + Back ile fare modunu kapatmaya izin ver
                    if (TryReadActiveGamepad(settings.GamepadIndex, out _, out XInputState kbState) &&
                        HandleStartBackCombo(kbState.Gamepad))
                    {
                        SetEnabled(false);
                    }

                    _wakeEvent.Reset();
                    _wakeEvent.Wait(80, ct);
                    lastFrameTicks = stopwatch.ElapsedTicks;
                    continue;
                }
                else
                {
                    SetKeyboardPausedState(false);
                }

                // 3) GAMEPAD OKUMA VE BAĞLANTI KOPMASI YÖNETİMİ
                if (!TryReadActiveGamepad(settings.GamepadIndex, out int activeSlot, out XInputState state))
                {
                    UpdateConnectionState(connected: false, activeSlot: -1);
                    ResetActiveState();

                    // Kol takılı değilse sık yoklama yapma; 400 ms sonra tekrar kontrol et.
                    _wakeEvent.Reset();
                    _wakeEvent.Wait(400, ct);
                    lastFrameTicks = stopwatch.ElapsedTicks;
                    continue;
                }

                UpdateConnectionState(connected: true, activeSlot: activeSlot);

                // Start + Back kombinasyonu kontrolü (aktifken kapatma)
                if (HandleStartBackCombo(state.Gamepad))
                {
                    SetEnabled(false);
                    ResetActiveState();
                    lastFrameTicks = stopwatch.ElapsedTicks;
                    continue;
                }

                // 4) AKTİF 120 Hz DÖNGÜ VE KARE SÜRESİ NORMALİZASYONU
                EnsureHighResTimer(true);

                long nowTicks = stopwatch.ElapsedTicks;
                double dt = (nowTicks - lastFrameTicks) / tickFrequency;
                lastFrameTicks = nowTicks;

                if (dt <= 0.0 || dt > MaxDeltaSeconds)
                {
                    dt = 1.0 / TargetHz;
                }

                if (Interlocked.Exchange(ref _releaseRequested, 0) == 1)
                {
                    _input.ReleaseAll();
                }

                ProcessGamepadFrame(state.Gamepad, settings, dt);

                // 120 Hz hedef kare süresine (8.333 ms) hassas uyku + kısa spin-wait
                WaitForNextFrame(stopwatch, nowTicks, tickFrequency, ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal kapanış
        }
        finally
        {
            ResetActiveState();
        }
    }

    private void ProcessGamepadFrame(XInputGamepad pad, AppSettings settings, double dt)
    {
        // A) Tetiklerle hız modu seçimi (LT: Yavaş/Hassas, RT: Hızlı)
        double speedMultiplier = 1.0;
        string modeName = "Normal";

        if (pad.bLeftTrigger > TriggerThreshold)
        {
            speedMultiplier = settings.PrecisionMultiplier;
            modeName = "Hassas (LT)";
        }
        else if (pad.bRightTrigger > TriggerThreshold)
        {
            speedMultiplier = settings.FastMultiplier;
            modeName = "Hızlı (RT)";
        }

        lock (_stateLock)
        {
            _speedMode = modeName;
        }

        // B) Sol Analog Çubuk -> Radyal ölü bölge + üstel hız eğrisi + alt-piksel birikim
        var (lx, ly) = ApplyRadialCurve(pad.sThumbLX, pad.sThumbLY, settings.Deadzone, settings.ResponseCurveExponent);
        if (lx == 0.0 && ly == 0.0)
        {
            _cursorAccumX = 0.0;
            _cursorAccumY = 0.0;
        }
        else
        {
            double pixelsPerSecond = settings.BaseSpeedPxPerSec * settings.Sensitivity * speedMultiplier;

            // XInput'ta +Y yukarıdır; Windows ekran koordinatlarında +Y aşağıdır, bu yüzden Y ters çevrilir.
            _cursorAccumX += lx * pixelsPerSecond * dt;
            _cursorAccumY += -ly * pixelsPerSecond * dt;

            int dx = (int)Math.Truncate(_cursorAccumX);
            int dy = (int)Math.Truncate(_cursorAccumY);

            if (dx != 0 || dy != 0)
            {
                _cursorAccumX -= dx;
                _cursorAccumY -= dy;
                _input.MoveMouseRelative(dx, dy);
            }
        }

        // C) Sağ Analog Çubuk -> Dikey ve yatay kaydırma (alt-piksel birikimli)
        var (rx, ry) = ApplyRadialCurve(pad.sThumbRX, pad.sThumbRY, settings.Deadzone, 1.8);
        if (rx == 0.0 && ry == 0.0)
        {
            _scrollAccumX = 0.0;
            _scrollAccumY = 0.0;
        }
        else
        {
            double scrollRate = BaseScrollUnitsPerSec * settings.ScrollSpeed;
            double verticalDir = settings.InvertScrollY ? -1.0 : 1.0;

            _scrollAccumY += ry * verticalDir * scrollRate * dt;
            _scrollAccumX += rx * scrollRate * dt;

            // Çok küçük birikimleri yutup anlamlı kaydırma adımları gönder
            if (Math.Abs(_scrollAccumY) >= 12.0)
            {
                int vDelta = (int)Math.Truncate(_scrollAccumY);
                _scrollAccumY -= vDelta;
                _input.ScrollVertical(vDelta);
            }

            if (Math.Abs(_scrollAccumX) >= 12.0)
            {
                int hDelta = (int)Math.Truncate(_scrollAccumX);
                _scrollAccumX -= hDelta;
                _input.ScrollHorizontal(hDelta);
            }
        }

        // D) Ayarlanabilir tuş eşlemeleri (A, B, X, Y, LB, RB)
        // Aynı eylem birden fazla tuşa atanmışsa herhangi biri basılıyken basılı kalmasını sağla.
        ApplyMappedButtons(pad, settings.Buttons);

        // E) D-Pad -> Klavye ok tuşları
        // Windows 11 Görev Çubuğu / Tepsi / UWP XAML pencereleri XInput D-Pad'i zaten yerel olarak işler;
        // bu pencerelerde ek VK_LEFT/RIGHT/UP/DOWN göndermek 2'şer 2'şer atlamaya yol açtığından atlanır.
        if (_foregroundHandlesNativeGamepadNav)
        {
            _input.ReleaseArrowKeys();
        }
        else
        {
            _input.SetArrowKeyState(Win32Native.VK_UP, pad.HasButton(XInputButtons.DPadUp));
            _input.SetArrowKeyState(Win32Native.VK_DOWN, pad.HasButton(XInputButtons.DPadDown));
            _input.SetArrowKeyState(Win32Native.VK_LEFT, pad.HasButton(XInputButtons.DPadLeft));
            _input.SetArrowKeyState(Win32Native.VK_RIGHT, pad.HasButton(XInputButtons.DPadRight));
        }
    }

    private void ApplyMappedButtons(XInputGamepad pad, ButtonMappingSettings map)
    {
        Span<(ButtonAction Action, bool Pressed)> bindings = stackalloc (ButtonAction, bool)[]
        {
            (map.A, pad.HasButton(XInputButtons.A)),
            (map.B, pad.HasButton(XInputButtons.B)),
            (map.X, pad.HasButton(XInputButtons.X)),
            (map.Y, pad.HasButton(XInputButtons.Y)),
            (map.LB, pad.HasButton(XInputButtons.LeftShoulder)),
            (map.RB, pad.HasButton(XInputButtons.RightShoulder))
        };

        bool toggleKeyboardPressed = false;

        // Her benzersiz eylem için birleştirilmiş basılı durumunu hesapla
        for (int i = 0; i < bindings.Length; i++)
        {
            ButtonAction action = bindings[i].Action;
            if (action == ButtonAction.None)
            {
                continue;
            }

            if (action == ButtonAction.ToggleKeyboard)
            {
                if (bindings[i].Pressed)
                {
                    toggleKeyboardPressed = true;
                }
                continue;
            }

            bool anyPressed = false;
            for (int j = 0; j < bindings.Length; j++)
            {
                if (bindings[j].Action == action && bindings[j].Pressed)
                {
                    anyPressed = true;
                    break;
                }
            }

            _input.SetActionState(action, anyPressed);
        }

        // Ekran klavyesi kısayolu kenar tetiklemeli çalışır (basılı tutulsa bile 1 kez tetiklenir)
        if (toggleKeyboardPressed && !_keyboardToggleLatched)
        {
            _keyboardToggleLatched = true;
            _input.ReleaseAll();
            TouchKeyboardHelper.ToggleAsync();
        }
        else if (!toggleKeyboardPressed)
        {
            _keyboardToggleLatched = false;
        }
    }

    /// <summary>
    /// Radyal ölü bölge ve üstel hız eğrisi hesaplar.
    /// Ölü bölge sınırında ani sıçrama olmaması için [deadzone, 1] aralığı [0, 1]'e yeniden ölçeklenir.
    /// </summary>
    private static (double X, double Y) ApplyRadialCurve(short rawX, short rawY, double deadzone, double exponent)
    {
        double x = rawX < 0 ? rawX / 32768.0 : rawX / 32767.0;
        double y = rawY < 0 ? rawY / 32768.0 : rawY / 32767.0;

        double magnitude = Math.Sqrt(x * x + y * y);
        if (magnitude <= deadzone || magnitude < 1e-6)
        {
            return (0.0, 0.0);
        }

        double clampedMag = Math.Min(magnitude, 1.0);
        double rescaled = (clampedMag - deadzone) / (1.0 - deadzone);
        double curved = Math.Pow(rescaled, exponent);

        return ((x / magnitude) * curved, (y / magnitude) * curved);
    }

    private bool HandleStartBackCombo(XInputGamepad pad)
    {
        bool bothPressed = pad.HasButton(XInputButtons.Start) && pad.HasButton(XInputButtons.Back);
        if (bothPressed && !_startBackLatched)
        {
            _startBackLatched = true;
            return true;
        }

        if (!bothPressed)
        {
            _startBackLatched = false;
        }

        return false;
    }

    private bool CheckStartBackWhileDisabled(int configuredSlot)
    {
        if (!TryReadActiveGamepad(configuredSlot, out _, out XInputState state))
        {
            _startBackLatched = false;
            return false;
        }

        return HandleStartBackCombo(state.Gamepad);
    }

    private static bool TryReadActiveGamepad(int configuredSlot, out int activeSlot, out XInputState state)
    {
        if (configuredSlot >= 0 && configuredSlot < XInputNative.MaxControllers)
        {
            if (XInputNative.TryGetState(configuredSlot, out state))
            {
                activeSlot = configuredSlot;
                return true;
            }

            activeSlot = -1;
            return false;
        }

        // Otomatik mod (-1): İlk bağlı XInput kolunu bul
        for (int i = 0; i < XInputNative.MaxControllers; i++)
        {
            if (XInputNative.TryGetState(i, out state))
            {
                activeSlot = i;
                return true;
            }
        }

        activeSlot = -1;
        state = default;
        return false;
    }

    private static int[] ScanConnectedSlots()
    {
        var list = new List<int>(XInputNative.MaxControllers);
        for (int i = 0; i < XInputNative.MaxControllers; i++)
        {
            if (XInputNative.TryGetState(i, out _))
            {
                list.Add(i);
            }
        }
        return list.ToArray();
    }

    private static int ResolveGamepadSlot(int configuredSlot, int[] connectedSlots)
    {
        if (configuredSlot >= 0)
        {
            return Array.IndexOf(connectedSlots, configuredSlot) >= 0 ? configuredSlot : -1;
        }

        return connectedSlots.Length > 0 ? connectedSlots[0] : -1;
    }

    private void RefreshForegroundWindowCached(long nowTicks, double tickFrequency, bool checkKeyboard)
    {
        double elapsedMs = (nowTicks - _lastForegroundCheckTicks) * 1000.0 / tickFrequency;
        if (elapsedMs < 50.0)
        {
            return;
        }

        _lastForegroundCheckTicks = nowTicks;
        var (procName, className, focusClassName) = Win32Native.GetForegroundWindowInfo();

        _foregroundIsGameBar =
            string.Equals(procName, "GameBar", StringComparison.OrdinalIgnoreCase) ||
            string.Equals(procName, "GamepadMouse.Widget", StringComparison.OrdinalIgnoreCase);

        _foregroundHandlesNativeGamepadNav =
            !_windowsNativeGamepadNavDisabled &&
            (IsNativeGamepadWindowClass(className) ||
             IsNativeGamepadWindowClass(focusClassName) ||
             (!string.IsNullOrEmpty(procName) && NativeGamepadProcessNames.Contains(procName)));

        _keyboardOpenCached = checkKeyboard && TouchKeyboardHelper.IsKeyboardOpen();
    }

    private static bool IsNativeGamepadWindowClass(string? className)
    {
        if (string.IsNullOrEmpty(className))
        {
            return false;
        }

        if (NativeGamepadWindowClasses.Contains(className))
        {
            return true;
        }

        // Windows 11 modern sağ-tık menüsü (Xaml_WindowedPopupClass), WinUI 3 PopupWindowSiteBridge,
        // DesktopWindowXamlSource ve InputSite XAML yüzeylerinin tamamını yakalar.
        return className.Contains("Xaml", StringComparison.OrdinalIgnoreCase) ||
               className.Contains("InputSite", StringComparison.OrdinalIgnoreCase) ||
               className.Contains("PopupWindowSiteBridge", StringComparison.OrdinalIgnoreCase) ||
               className.Contains("DesktopWindowContentBridge", StringComparison.OrdinalIgnoreCase) ||
               className.Equals("PopupHost", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsWindowsNativeGamepadNavDisabled()
    {
        try
        {
            object? val = Registry.GetValue(
                @"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Input\Settings\ControllerProcessor\ControllerToVKMapping",
                "Enabled",
                null);
            return val is int intVal && intVal == 0;
        }
        catch
        {
            return false;
        }
    }

    private void UpdateConnectionState(bool connected, int activeSlot)
    {
        bool changed;
        lock (_stateLock)
        {
            changed = _gamepadConnected != connected || _activeGamepadIndex != activeSlot;
            _gamepadConnected = connected;
            _activeGamepadIndex = activeSlot;
        }

        if (changed)
        {
            StateChanged?.Invoke();
        }
    }

    private void SetGameBarPausedState(bool paused)
    {
        bool changed;
        lock (_stateLock)
        {
            changed = _gameBarPaused != paused;
            _gameBarPaused = paused;
        }

        if (changed)
        {
            StateChanged?.Invoke();
        }
    }

    private void SetKeyboardPausedState(bool paused)
    {
        bool changed;
        lock (_stateLock)
        {
            changed = _keyboardPaused != paused;
            _keyboardPaused = paused;
        }

        if (changed)
        {
            StateChanged?.Invoke();
        }
    }

    private void ResetActiveState()
    {
        _input.ReleaseAll();
        _cursorAccumX = 0.0;
        _cursorAccumY = 0.0;
        _scrollAccumX = 0.0;
        _scrollAccumY = 0.0;
        EnsureHighResTimer(false);
    }

    private void EnsureHighResTimer(bool enable)
    {
        if (enable && !_highResTimerActive)
        {
            _ = Win32Native.timeBeginPeriod(1);
            _highResTimerActive = true;
        }
        else if (!enable && _highResTimerActive)
        {
            _ = Win32Native.timeEndPeriod(1);
            _highResTimerActive = false;
        }
    }

    private static void WaitForNextFrame(Stopwatch sw, long frameStartTicks, double tickFrequency, CancellationToken ct)
    {
        double targetTicks = TargetFrameMs * tickFrequency / 1000.0;
        long deadlineTicks = frameStartTicks + (long)targetTicks;

        while (!ct.IsCancellationRequested)
        {
            long remainingTicks = deadlineTicks - sw.ElapsedTicks;
            if (remainingTicks <= 0)
            {
                break;
            }

            double remainingMs = remainingTicks * 1000.0 / tickFrequency;
            if (remainingMs > 2.0)
            {
                Thread.Sleep(1);
            }
            else
            {
                Thread.SpinWait(50);
            }
        }
    }

    public void Dispose()
    {
        _cts.Cancel();
        _wakeEvent.Set();

        if (_workerThread.IsAlive)
        {
            _workerThread.Join(1500);
        }

        ResetActiveState();
        _wakeEvent.Dispose();
        _cts.Dispose();
    }
}
