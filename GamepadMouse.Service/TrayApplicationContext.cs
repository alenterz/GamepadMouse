using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Security.Principal;
using GamepadMouse.Service.Models;
using GamepadMouse.Service.Services;

namespace GamepadMouse.Service;

/// <summary>
/// Ayrı bir pencere açmadan yalnızca sistem tepsisinde (System Tray) çalışan uygulama bağlamı.
/// </summary>
public sealed class TrayApplicationContext : ApplicationContext
{
    private readonly SettingsStore _settingsStore;
    private readonly GamepadMouseEngine _engine;
    private readonly NamedPipeIpcServer _ipcServer;
    private readonly SynchronizationContext _uiContext;

    private readonly NotifyIcon _trayIcon;
    private readonly ToolStripMenuItem _statusHeaderItem;
    private readonly ToolStripMenuItem _toggleMenuItem;

    private readonly Icon _iconEnabled;
    private readonly Icon _iconPaused;
    private readonly Icon _iconDisabled;
    private readonly bool _isElevated;
    private readonly bool _hasUiAccess;

    public TrayApplicationContext()
    {
        _isElevated = IsRunningElevated();
        _hasUiAccess = IsRunningWithUiAccess();
        _uiContext = SynchronizationContext.Current ?? new WindowsFormsSynchronizationContext();
        _settingsStore = new SettingsStore();
        _engine = new GamepadMouseEngine(_settingsStore);
        _ipcServer = new NamedPipeIpcServer(_engine);

        _iconEnabled = CreateStatusIcon(Color.FromArgb(46, 204, 113));   // Yeşil: Aktif
        _iconPaused = CreateStatusIcon(Color.FromArgb(241, 196, 15));    // Sarı: Game Bar Duraklatıldı
        _iconDisabled = CreateStatusIcon(Color.FromArgb(149, 165, 166)); // Gri: Kapalı

        _statusHeaderItem = new ToolStripMenuItem("Durum: Kapalı") { Enabled = false };
        _toggleMenuItem = new ToolStripMenuItem("Fare Modunu Aç", null, (_, _) => _engine.ToggleEnabled());

        var openSettingsItem = new ToolStripMenuItem("Ayarlar Klasörünü Aç", null, OpenSettingsFolder);
        var exitItem = new ToolStripMenuItem("Çıkış", null, (_, _) => ExitThread());

        var contextMenu = new ContextMenuStrip();
        contextMenu.Items.Add(_statusHeaderItem);
        contextMenu.Items.Add(new ToolStripSeparator());
        contextMenu.Items.Add(_toggleMenuItem);
        contextMenu.Items.Add(openSettingsItem);
        contextMenu.Items.Add(new ToolStripSeparator());
        contextMenu.Items.Add(exitItem);

        _trayIcon = new NotifyIcon
        {
            Icon = _iconDisabled,
            Text = "GamepadMouse - Kapalı",
            ContextMenuStrip = contextMenu,
            Visible = true
        };
        _trayIcon.DoubleClick += (_, _) => _engine.ToggleEnabled();

        _engine.StateChanged += OnEngineStateChanged;
        RefreshTrayUi();
    }

    private void OnEngineStateChanged()
    {
        _uiContext.Post(_ => RefreshTrayUi(), null);
    }

    private void RefreshTrayUi()
    {
        IpcStatus status = _engine.GetStatus();
        string privTag = _hasUiAccess ? " [UIAccess]" : (_isElevated ? " [Yönetici]" : "");

        if (!status.Enabled)
        {
            _trayIcon.Icon = _iconDisabled;
            _trayIcon.Text = $"GamepadMouse{privTag} - Kapalı";
            _statusHeaderItem.Text = $"Durum: Kapalı{privTag}";
            _toggleMenuItem.Text = "Fare Modunu Aç";
        }
        else if (status.GameBarPaused)
        {
            _trayIcon.Icon = _iconPaused;
            _trayIcon.Text = $"GamepadMouse{privTag} - Game Bar'da Duraklatıldı";
            _statusHeaderItem.Text = $"Durum: Game Bar Odaklı{privTag}";
            _toggleMenuItem.Text = "Fare Modunu Kapat";
        }
        else if (status.KeyboardPaused)
        {
            _trayIcon.Icon = _iconPaused;
            _trayIcon.Text = $"GamepadMouse{privTag} - Klavye Açık (Duraklatıldı)";
            _statusHeaderItem.Text = $"Durum: Klavye Açık (Duraklatıldı){privTag}";
            _toggleMenuItem.Text = "Fare Modunu Kapat";
        }
        else
        {
            string padText = status.GamepadConnected
                ? $"Kol #{status.ActiveGamepadIndex + 1} Bağlı"
                : "Gamepad Bekleniyor";

            _trayIcon.Icon = _iconEnabled;
            _trayIcon.Text = $"GamepadMouse{privTag} - Aktif ({padText})";
            _statusHeaderItem.Text = $"Durum: Aktif - {padText}{privTag}";
            _toggleMenuItem.Text = "Fare Modunu Kapat";
        }
    }

    private static bool IsRunningWithUiAccess()
    {
        const uint TOKEN_QUERY = 0x0008;
        const int TokenUIAccess = 26;

        if (!OpenProcessToken(Process.GetCurrentProcess().Handle, TOKEN_QUERY, out IntPtr tokenHandle))
        {
            return false;
        }

        try
        {
            uint uiAccess = 0;
            bool ok = GetTokenInformation(tokenHandle, TokenUIAccess, out uiAccess, sizeof(uint), out _);
            return ok && uiAccess != 0;
        }
        finally
        {
            CloseHandle(tokenHandle);
        }
    }

    [System.Runtime.InteropServices.DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool OpenProcessToken(IntPtr processHandle, uint desiredAccess, out IntPtr tokenHandle);

    [System.Runtime.InteropServices.DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool GetTokenInformation(
        IntPtr tokenHandle,
        int tokenInformationClass,
        out uint tokenInformation,
        uint tokenInformationLength,
        out uint returnLength);

    [System.Runtime.InteropServices.DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool CloseHandle(IntPtr hObject);

    private static bool IsRunningElevated()
    {
        try
        {
            using WindowsIdentity identity = WindowsIdentity.GetCurrent();
            var principal = new WindowsPrincipal(identity);
            return principal.IsInRole(WindowsBuiltInRole.Administrator);
        }
        catch
        {
            return false;
        }
    }

    private void OpenSettingsFolder(object? sender, EventArgs e)
    {
        try
        {
            Directory.CreateDirectory(_settingsStore.SettingsDirectory);
            Process.Start(new ProcessStartInfo
            {
                FileName = _settingsStore.SettingsDirectory,
                UseShellExecute = true
            });
        }
        catch
        {
            // Klasör açılamazsa sessizce yok say
        }
    }

    /// <summary>
    /// Harici .ico dosyasına ihtiyaç duymadan 16x16 durum ikonu üretir.
    /// </summary>
    private static Icon CreateStatusIcon(Color fillColor)
    {
        using var bmp = new Bitmap(16, 16);
        using (Graphics g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Color.Transparent);

            using var bgBrush = new SolidBrush(fillColor);
            using var borderPen = new Pen(Color.FromArgb(30, 30, 30), 1.5f);
            g.FillEllipse(bgBrush, 1, 1, 13, 13);
            g.DrawEllipse(borderPen, 1, 1, 13, 13);

            // Ortada küçük imleç/nokta göstergesi
            using var centerBrush = new SolidBrush(Color.White);
            g.FillEllipse(centerBrush, 5, 5, 5, 5);
        }

        IntPtr hIcon = bmp.GetHicon();
        try
        {
            using Icon temp = Icon.FromHandle(hIcon);
            return (Icon)temp.Clone();
        }
        finally
        {
            DestroyIcon(hIcon);
        }
    }

    [System.Runtime.InteropServices.DllImport("user32.dll", SetLastError = true)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _engine.StateChanged -= OnEngineStateChanged;
            _ipcServer.Dispose();
            _engine.Dispose();

            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _iconEnabled.Dispose();
            _iconPaused.Dispose();
            _iconDisabled.Dispose();
        }

        base.Dispose(disposing);
    }
}
