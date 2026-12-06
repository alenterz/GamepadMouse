using System;
using System.Collections.Generic;
using System.Globalization;
using System.Threading.Tasks;
using GamepadMouse.Widget.Models;
using GamepadMouse.Widget.Services;
using Microsoft.Gaming.XboxGameBar;
using Windows.ApplicationModel;
using Windows.Foundation.Metadata;
using Windows.UI;
using Windows.UI.Core;
using Windows.UI.Xaml;
using Windows.UI.Xaml.Controls;
using Windows.UI.Xaml.Controls.Primitives;
using Windows.UI.Xaml.Input;
using Windows.UI.Xaml.Media;
using Windows.UI.Xaml.Navigation;

namespace GamepadMouse.Widget
{
    public sealed partial class MainPage : Page
    {
        private sealed class OptionItem
        {
            public string Value { get; set; }
            public string Label { get; set; }
            public override string ToString() => Label;
        }

        private static readonly List<OptionItem> ActionOptions = new List<OptionItem>
        {
            new OptionItem { Value = "LeftClick", Label = "Sol Tık" },
            new OptionItem { Value = "RightClick", Label = "Sağ Tık" },
            new OptionItem { Value = "MiddleClick", Label = "Orta Tık" },
            new OptionItem { Value = "BrowserBack", Label = "Tarayıcı Geri" },
            new OptionItem { Value = "BrowserForward", Label = "Tarayıcı İleri" },
            new OptionItem { Value = "Enter", Label = "Enter" },
            new OptionItem { Value = "Escape", Label = "Esc" },
            new OptionItem { Value = "Space", Label = "Boşluk" },
            new OptionItem { Value = "ToggleKeyboard", Label = "Ekran Klavyesi" },
            new OptionItem { Value = "None", Label = "Yok" }
        };

        private static readonly List<OptionItem> SlotOptions = new List<OptionItem>
        {
            new OptionItem { Value = "-1", Label = "Otomatik (İlk Bağlı Kol)" },
            new OptionItem { Value = "0", Label = "Gamepad #1 (Port 0)" },
            new OptionItem { Value = "1", Label = "Gamepad #2 (Port 1)" },
            new OptionItem { Value = "2", Label = "Gamepad #3 (Port 2)" },
            new OptionItem { Value = "3", Label = "Gamepad #4 (Port 3)" }
        };

        private readonly PipeIpcClient _ipcClient = new PipeIpcClient();
        private readonly DispatcherTimer _pollTimer = new DispatcherTimer();
        private readonly DispatcherTimer _settingsDebounceTimer = new DispatcherTimer();

        private XboxGameBarWidget _widget;
        private bool _isUiReady;
        private bool _suppressUiEvents = true;
        private bool _initialSettingsLoaded;
        private bool _serviceOnline;
        private bool _isMouseEnabled;
        private bool _suppressFirstMoveFromPrimary = true;
        private bool _lastFocusWasProgrammatic = true;
        private DateTime _activatedAtUtc = DateTime.MinValue;
        private DateTime _lastAutoLaunchUtc = DateTime.MinValue;
        private bool _isLaunchingService;

        public MainPage()
        {
            this.InitializeComponent();
            _isUiReady = true;
            InitializeComboBoxes();

            _pollTimer.Interval = TimeSpan.FromMilliseconds(750);
            _pollTimer.Tick += PollTimer_Tick;

            _settingsDebounceTimer.Interval = TimeSpan.FromMilliseconds(120);
            _settingsDebounceTimer.Tick += SettingsDebounceTimer_Tick;

            this.Loaded += MainPage_Loaded;
            this.Unloaded += MainPage_Unloaded;
            this.GettingFocus += MainPage_GettingFocus;
        }

        protected override void OnNavigatedTo(NavigationEventArgs e)
        {
            base.OnNavigatedTo(e);
            _widget = e.Parameter as XboxGameBarWidget;

            if (_widget != null)
            {
                _widget.VisibleChanged += Widget_VisibleChanged;
            }
        }

        private void InitializeComboBoxes()
        {
            _suppressUiEvents = true;
            try
            {
                GamepadSlotCombo.ItemsSource = SlotOptions;
                MapACombo.ItemsSource = ActionOptions;
                MapBCombo.ItemsSource = ActionOptions;
                MapXCombo.ItemsSource = ActionOptions;
                MapYCombo.ItemsSource = ActionOptions;
                MapLBCombo.ItemsSource = ActionOptions;
                MapRBCombo.ItemsSource = ActionOptions;

                ApplySettingsToUi(new AppSettingsDto());
            }
            finally
            {
                _suppressUiEvents = false;
            }
        }

        private async void MainPage_Loaded(object sender, RoutedEventArgs e)
        {
            Window.Current.CoreWindow.Activated += CoreWindow_Activated;
            _pollTimer.Start();

            if (_widget != null)
            {
                await _ipcClient.SetGameBarFocusAsync(_widget.Visible);
            }

            await RefreshStatusAsync();
        }

        private async void MainPage_Unloaded(object sender, RoutedEventArgs e)
        {
            _pollTimer.Stop();
            _settingsDebounceTimer.Stop();
            this.GettingFocus -= MainPage_GettingFocus;
            if (Window.Current != null && Window.Current.CoreWindow != null)
            {
                Window.Current.CoreWindow.Activated -= CoreWindow_Activated;
            }

            if (_widget != null)
            {
                _widget.VisibleChanged -= Widget_VisibleChanged;
                await _ipcClient.SetGameBarFocusAsync(false);
            }
        }

        private void MainPage_GettingFocus(UIElement sender, GettingFocusEventArgs args)
        {
            if (!_isUiReady)
            {
                return;
            }

            if (args.FocusState == FocusState.Pointer)
            {
                _suppressFirstMoveFromPrimary = false;
                _lastFocusWasProgrammatic = false;
                return;
            }

            Control primary = EnableButton.IsEnabled
                ? (Control)EnableButton
                : (ServiceOfflineBanner.Visibility == Visibility.Visible ? (Control)StartServiceButton : null);

            if (primary == null)
            {
                return;
            }

            // 1) Widget dışından ilk kez odak girerken hedef daima Aç/Kapa butonu olsun
            if (args.OldFocusedElement == null)
            {
                _lastFocusWasProgrammatic = args.FocusState != FocusState.Keyboard;

                if (args.NewFocusedElement != primary)
                {
                    args.TrySetNewFocusedElement(primary);
                }

                // Görünür klavye/gamepad odağı zaten ilk girişte doğrudan primary üzerine geldiyse,
                // yalnızca pencere yeni etkinleştiğinde (350 ms içinde) gelebilecek çift Aşağı tuşunu koru.
                return;
            }

            // 2) Game Bar başlığından Aşağı basıldığında pencere etkinleşip otomatik primary'ye odaklanır,
            // hemen ardından aynı Aşağı tuşu (veya gizli Programmatic odak sonrası ilk Aşağı) kaydırıcıya atlayabilir.
            if (args.NewFocusedElement != primary && _suppressFirstMoveFromPrimary)
            {
                bool withinActivationWindow = (DateTime.UtcNow - _activatedAtUtc).TotalMilliseconds < 400;
                if (_lastFocusWasProgrammatic || withinActivationWindow || args.OldFocusedElement != primary)
                {
                    _suppressFirstMoveFromPrimary = false;
                    _lastFocusWasProgrammatic = false;

                    if (args.OldFocusedElement == primary)
                    {
                        args.Cancel = true;
                        _ = Dispatcher.RunAsync(CoreDispatcherPriority.Normal, () => primary.Focus(FocusState.Keyboard));
                    }
                    else
                    {
                        args.TrySetNewFocusedElement(primary);
                    }
                    return;
                }
            }

            _suppressFirstMoveFromPrimary = false;
            _lastFocusWasProgrammatic = false;
        }

        private async void Widget_VisibleChanged(XboxGameBarWidget sender, object args)
        {
            try
            {
                // Game Bar kapandığında veya açıldığında servise odak durumunu bildir
                bool isVisible = sender.Visible;
                _suppressFirstMoveFromPrimary = true;
                if (isVisible)
                {
                    _activatedAtUtc = DateTime.UtcNow;
                }
                await _ipcClient.SetGameBarFocusAsync(isVisible);

                await Dispatcher.RunAsync(CoreDispatcherPriority.Normal, async () =>
                {
                    if (isVisible)
                    {
                        await RefreshStatusAsync();
                    }
                });
            }
            catch
            {
                // Pencere kapanırken gelen geç olayları yut
            }
        }

        private async void CoreWindow_Activated(CoreWindow sender, WindowActivatedEventArgs args)
        {
            if (_widget == null) return;

            try
            {
                bool focused = args.WindowActivationState != CoreWindowActivationState.Deactivated;
                if (focused)
                {
                    _activatedAtUtc = DateTime.UtcNow;
                    _suppressFirstMoveFromPrimary = true;
                }
                else
                {
                    _suppressFirstMoveFromPrimary = true;
                    _lastFocusWasProgrammatic = true;
                }
                await _ipcClient.SetGameBarFocusAsync(focused);
            }
            catch
            {
                // Odak bildirimi hatasını yut
            }
        }

        private async void PollTimer_Tick(object sender, object e)
        {
            await RefreshStatusAsync();
        }

        private async Task RefreshStatusAsync()
        {
            IpcResponseDto response = await _ipcClient.GetStatusAsync();
            if (!response.Success || response.Status == null)
            {
                SetOfflineUi();
                await TryAutoLaunchServiceAsync(force: false);
                return;
            }

            bool justReconnected = !_serviceOnline;
            _serviceOnline = true;
            ApplyStatusToUi(response.Status, loadSettings: !_initialSettingsLoaded || justReconnected);
            _initialSettingsLoaded = true;
        }

        private async Task TryAutoLaunchServiceAsync(bool force)
        {
            if (_isLaunchingService) return;
            if (!force && (DateTime.UtcNow - _lastAutoLaunchUtc).TotalSeconds < 8)
            {
                return;
            }

            _isLaunchingService = true;
            _lastAutoLaunchUtc = DateTime.UtcNow;

            try
            {
                if (ApiInformation.IsApiContractPresent("Windows.ApplicationModel.FullTrustAppContract", 1, 0))
                {
                    ServiceStatusText.Text = "Servis başlatılıyor...";
                    ServiceOfflineText.Text = "Arka plan servisi otomatik başlatılıyor...";
                    await FullTrustProcessLauncher.LaunchFullTrustProcessForCurrentAppAsync();

                    // Servisin Named Pipe'ı açması için kısa bekleme, ardından hemen yeniden dene
                    await Task.Delay(500);
                    IpcResponseDto retry = await _ipcClient.GetStatusAsync();
                    if (retry.Success && retry.Status != null)
                    {
                        _serviceOnline = true;
                        ApplyStatusToUi(retry.Status, loadSettings: true);
                        _initialSettingsLoaded = true;
                    }
                }
                else
                {
                    ServiceOfflineText.Text = "Otomatik başlatma desteklenmiyor; GamepadMouse.Service.exe'yi manuel çalıştırın.";
                }
            }
            catch (Exception ex)
            {
                ServiceOfflineText.Text = "Servis başlatılamadı: " + ex.Message;
            }
            finally
            {
                _isLaunchingService = false;
            }
        }

        private async void StartServiceButton_Click(object sender, RoutedEventArgs e)
        {
            await TryAutoLaunchServiceAsync(force: true);
        }

        private void SetOfflineUi()
        {
            _serviceOnline = false;
            ServiceDot.Fill = new SolidColorBrush(Color.FromArgb(255, 231, 76, 60));
            ServiceStatusText.Text = _isLaunchingService ? "Servis başlatılıyor..." : "Servis Bağlı Değil";
            GamepadStatusText.Text = "Gamepad: Bilinmiyor";
            SpeedModeText.Text = "Mod: -";
            ServiceOfflineBanner.Visibility = Visibility.Visible;
            if (!_isLaunchingService)
            {
                ServiceOfflineText.Text = "Arka plan servisi kapalı. Otomatik başlatma bekleniyor veya Başlat'a tıklayın.";
            }
            GameBarPauseBanner.Visibility = Visibility.Collapsed;
            EnableButton.IsEnabled = false;
            EnableButton.Content = "Servis Bekleniyor...";
            EnableButton.Background = new SolidColorBrush(Color.FromArgb(255, 52, 59, 74));
            SettingsPanel.IsHitTestVisible = false;
            SettingsPanel.Opacity = 0.55;
        }

        private void ApplyStatusToUi(ServiceStatusDto status, bool loadSettings)
        {
            ServiceOfflineBanner.Visibility = Visibility.Collapsed;
            EnableButton.IsEnabled = true;
            _isMouseEnabled = status.Enabled;
            SettingsPanel.IsHitTestVisible = true;
            SettingsPanel.Opacity = 1.0;

            if (!status.Enabled)
            {
                ServiceDot.Fill = new SolidColorBrush(Color.FromArgb(255, 149, 165, 166));
                ServiceStatusText.Text = "Servis Hazır (Kapalı)";
                EnableButton.Content = "Fare Modu: KAPALI  •  Açmak için A";
                EnableButton.Background = new SolidColorBrush(Color.FromArgb(255, 52, 59, 74));
            }
            else if (status.GameBarPaused)
            {
                ServiceDot.Fill = new SolidColorBrush(Color.FromArgb(255, 241, 196, 15));
                ServiceStatusText.Text = "Aktif (Game Bar'da Duraklatıldı)";
                EnableButton.Content = "Fare Modu: AÇIK  •  Kapatmak için A";
                EnableButton.Background = new SolidColorBrush(Color.FromArgb(255, 39, 153, 88));
            }
            else if (status.KeyboardPaused)
            {
                ServiceDot.Fill = new SolidColorBrush(Color.FromArgb(255, 241, 196, 15));
                ServiceStatusText.Text = "Aktif (Ekran Klavyesi Açık)";
                EnableButton.Content = "Fare Modu: AÇIK  •  Kapatmak için A";
                EnableButton.Background = new SolidColorBrush(Color.FromArgb(255, 39, 153, 88));
            }
            else
            {
                ServiceDot.Fill = new SolidColorBrush(Color.FromArgb(255, 46, 204, 113));
                ServiceStatusText.Text = "Fare Modu Aktif";
                EnableButton.Content = "Fare Modu: AÇIK  •  Kapatmak için A";
                EnableButton.Background = new SolidColorBrush(Color.FromArgb(255, 39, 153, 88));
            }

            GameBarPauseBanner.Visibility = status.Enabled && status.GameBarPaused
                ? Visibility.Visible
                : Visibility.Collapsed;

            if (status.GamepadConnected && status.ActiveGamepadIndex >= 0)
            {
                GamepadStatusText.Text = string.Format(
                    CultureInfo.InvariantCulture,
                    "Gamepad: Kol #{0} Bağlı ({1} kol algılandı)",
                    status.ActiveGamepadIndex + 1,
                    status.ConnectedSlots.Count);
            }
            else
            {
                GamepadStatusText.Text = "Gamepad: Takılı değil (otomatik bekleniyor)";
            }

            SpeedModeText.Text = "Mod: " + (string.IsNullOrEmpty(status.SpeedMode) ? "Normal" : status.SpeedMode);

            _suppressUiEvents = true;
            try
            {
                if (loadSettings && status.Settings != null)
                {
                    ApplySettingsToUi(status.Settings);
                }
            }
            finally
            {
                _suppressUiEvents = false;
            }
        }

        private void ApplySettingsToUi(AppSettingsDto s)
        {
            DeadzoneSlider.Value = Math.Round(s.Deadzone * 100.0);
            SensitivitySlider.Value = s.Sensitivity;
            CurveSlider.Value = s.ResponseCurveExponent;
            PrecisionSlider.Value = s.PrecisionMultiplier;
            FastSlider.Value = s.FastMultiplier;
            ScrollSpeedSlider.Value = s.ScrollSpeed;
            InvertScrollToggle.IsOn = s.InvertScrollY;
            AutoPauseGameBarToggle.IsOn = s.AutoPauseInGameBar;
            AutoPauseKeyboardToggle.IsOn = s.AutoPauseOnKeyboard;
            StartBackWakeToggle.IsOn = s.StartBackToggleWhenDisabled;

            SelectComboByValue(GamepadSlotCombo, s.GamepadIndex.ToString(CultureInfo.InvariantCulture));
            if (s.Buttons != null)
            {
                SelectComboByValue(MapACombo, s.Buttons.A);
                SelectComboByValue(MapBCombo, s.Buttons.B);
                SelectComboByValue(MapXCombo, s.Buttons.X);
                SelectComboByValue(MapYCombo, s.Buttons.Y);
                SelectComboByValue(MapLBCombo, s.Buttons.LB);
                SelectComboByValue(MapRBCombo, s.Buttons.RB);
            }

            UpdateValueLabels();
        }

        private AppSettingsDto ReadSettingsFromUi()
        {
            int slot = -1;
            int.TryParse(GetSelectedComboValue(GamepadSlotCombo, "-1"), out slot);

            return new AppSettingsDto
            {
                Deadzone = Math.Round(DeadzoneSlider.Value) / 100.0,
                Sensitivity = Math.Round(SensitivitySlider.Value, 2),
                BaseSpeedPxPerSec = 1400.0,
                ResponseCurveExponent = Math.Round(CurveSlider.Value, 2),
                PrecisionMultiplier = Math.Round(PrecisionSlider.Value, 2),
                FastMultiplier = Math.Round(FastSlider.Value, 2),
                ScrollSpeed = Math.Round(ScrollSpeedSlider.Value, 2),
                InvertScrollY = InvertScrollToggle.IsOn,
                GamepadIndex = slot,
                AutoPauseInGameBar = AutoPauseGameBarToggle.IsOn,
                AutoPauseOnKeyboard = AutoPauseKeyboardToggle.IsOn,
                StartBackToggleWhenDisabled = StartBackWakeToggle.IsOn,
                Buttons = new ButtonMappingDto
                {
                    A = GetSelectedComboValue(MapACombo, "LeftClick"),
                    B = GetSelectedComboValue(MapBCombo, "RightClick"),
                    X = GetSelectedComboValue(MapXCombo, "MiddleClick"),
                    Y = GetSelectedComboValue(MapYCombo, "ToggleKeyboard"),
                    LB = GetSelectedComboValue(MapLBCombo, "BrowserBack"),
                    RB = GetSelectedComboValue(MapRBCombo, "BrowserForward")
                }
            };
        }

        private void UpdateValueLabels()
        {
            if (!_isUiReady) return;

            DeadzoneValueText.Text = string.Format(CultureInfo.InvariantCulture, "%{0:0}", DeadzoneSlider.Value);
            SensitivityValueText.Text = string.Format(CultureInfo.InvariantCulture, "{0:0.00}x", SensitivitySlider.Value);
            CurveValueText.Text = string.Format(CultureInfo.InvariantCulture, "{0:0.00}", CurveSlider.Value);
            PrecisionValueText.Text = string.Format(CultureInfo.InvariantCulture, "{0:0.00}x", PrecisionSlider.Value);
            FastValueText.Text = string.Format(CultureInfo.InvariantCulture, "{0:0.00}x", FastSlider.Value);
            ScrollSpeedValueText.Text = string.Format(CultureInfo.InvariantCulture, "{0:0.00}x", ScrollSpeedSlider.Value);
        }

        private async void EnableButton_Click(object sender, RoutedEventArgs e)
        {
            if (_suppressUiEvents) return;

            _suppressFirstMoveFromPrimary = false;
            _lastFocusWasProgrammatic = false;

            IpcResponseDto response = await _ipcClient.SetEnabledAsync(!_isMouseEnabled);
            if (response.Success && response.Status != null)
            {
                ApplyStatusToUi(response.Status, loadSettings: false);
            }
            else
            {
                SetOfflineUi();
            }
        }

        private void SettingSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
        {
            UpdateValueLabels();
            if (_suppressUiEvents) return;

            ScheduleSettingsPush();
        }

        private void SettingControl_Changed(object sender, RoutedEventArgs e)
        {
            if (_suppressUiEvents) return;

            ScheduleSettingsPush();
        }

        private void ScheduleSettingsPush()
        {
            _settingsDebounceTimer.Stop();
            _settingsDebounceTimer.Start();
        }

        private async void SettingsDebounceTimer_Tick(object sender, object e)
        {
            _settingsDebounceTimer.Stop();
            AppSettingsDto updated = ReadSettingsFromUi();

            IpcResponseDto response = await _ipcClient.UpdateSettingsAsync(updated);
            if (response.Success && response.Status != null)
            {
                ApplyStatusToUi(response.Status, loadSettings: false);
            }
            else
            {
                SetOfflineUi();
            }
        }

        private async void ResetDefaultsButton_Click(object sender, RoutedEventArgs e)
        {
            var defaults = new AppSettingsDto();
            _suppressUiEvents = true;
            try
            {
                ApplySettingsToUi(defaults);
            }
            finally
            {
                _suppressUiEvents = false;
            }

            IpcResponseDto response = await _ipcClient.UpdateSettingsAsync(defaults);
            if (response.Success && response.Status != null)
            {
                ApplyStatusToUi(response.Status, loadSettings: true);
            }
        }

        private static void SelectComboByValue(ComboBox combo, string value)
        {
            if (combo.ItemsSource is List<OptionItem> items)
            {
                for (int i = 0; i < items.Count; i++)
                {
                    if (string.Equals(items[i].Value, value, StringComparison.OrdinalIgnoreCase))
                    {
                        combo.SelectedIndex = i;
                        return;
                    }
                }
            }
        }

        private static string GetSelectedComboValue(ComboBox combo, string fallback)
        {
            var selected = combo.SelectedItem as OptionItem;
            return selected != null ? selected.Value : fallback;
        }
    }
}
