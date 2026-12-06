using System.Text.Json.Serialization;

namespace GamepadMouse.Service.Models;

/// <summary>
/// Gamepad tuşlarına atanabilecek fare ve klavye eylemleri.
/// </summary>
[JsonConverter(typeof(JsonStringEnumConverter))]
public enum ButtonAction
{
    None,
    LeftClick,
    RightClick,
    MiddleClick,
    BrowserBack,
    BrowserForward,
    Enter,
    Escape,
    Space,
    ToggleKeyboard
}

/// <summary>
/// Özelleştirilebilir gamepad tuş eşlemeleri.
/// </summary>
public sealed class ButtonMappingSettings
{
    public ButtonAction A { get; set; } = ButtonAction.LeftClick;
    public ButtonAction B { get; set; } = ButtonAction.RightClick;
    public ButtonAction X { get; set; } = ButtonAction.MiddleClick;
    public ButtonAction Y { get; set; } = ButtonAction.ToggleKeyboard;
    public ButtonAction LB { get; set; } = ButtonAction.BrowserBack;
    public ButtonAction RB { get; set; } = ButtonAction.BrowserForward;

    public ButtonMappingSettings Clone() => new()
    {
        A = A,
        B = B,
        X = X,
        Y = Y,
        LB = LB,
        RB = RB
    };
}

/// <summary>
/// %AppData%\GamepadMouse\settings.json dosyasında saklanan uygulama ayarları.
/// </summary>
public sealed class AppSettings
{
    /// <summary>Radyal ölü bölge oranı (0.02 - 0.45, varsayılan 0.15 = %15).</summary>
    public double Deadzone { get; set; } = 0.15;

    /// <summary>Genel imleç hassasiyet çarpanı (0.2 - 3.0, varsayılan 1.0).</summary>
    public double Sensitivity { get; set; } = 1.0;

    /// <summary>1.0 hassasiyette maksimum imleç hızı (piksel/saniye).</summary>
    public double BaseSpeedPxPerSec { get; set; } = 1400.0;

    /// <summary>Üstel hız eğrisi üssü (1.0 doğrusal, 2.2 hassas üstel eğri).</summary>
    public double ResponseCurveExponent { get; set; } = 2.2;

    /// <summary>Sol tetik (LT) basılıyken uygulanan yavaş/hassas mod çarpanı.</summary>
    public double PrecisionMultiplier { get; set; } = 0.35;

    /// <summary>Sağ tetik (RT) basılıyken uygulanan hızlı mod çarpanı.</summary>
    public double FastMultiplier { get; set; } = 2.2;

    /// <summary>Sağ analog çubuk kaydırma (scroll) hız çarpanı (0.2 - 4.0).</summary>
    public double ScrollSpeed { get; set; } = 1.0;

    /// <summary>Dikey kaydırma yönünü ters çevirir.</summary>
    public bool InvertScrollY { get; set; } = false;

    /// <summary>Hangi gamepad'in okunacağı (-1: Otomatik ilk bağlı kol, 0-3: Sabit XInput portu).</summary>
    public int GamepadIndex { get; set; } = -1;

    /// <summary>Xbox Game Bar ön plandayken fare kontrolünü otomatik duraklatır.</summary>
    public bool AutoPauseInGameBar { get; set; } = true;

    /// <summary>Windows Ekran / Gamepad Klavyesi açıkken fare kontrolünü otomatik duraklatır.</summary>
    public bool AutoPauseOnKeyboard { get; set; } = true;

    /// <summary>
    /// Uygulama kapalıyken Start + Back kombinasyonuyla yeniden açmayı dinler.
    /// False yapılırsa kapalıyken sıfır XInput çağrısı yapılır (yalnızca widget/tray ile açılır).
    /// </summary>
    public bool StartBackToggleWhenDisabled { get; set; } = true;

    /// <summary>Gamepad tuş eşlemeleri.</summary>
    public ButtonMappingSettings Buttons { get; set; } = new();

    public void Clamp()
    {
        Deadzone = Math.Clamp(Deadzone, 0.02, 0.45);
        Sensitivity = Math.Clamp(Sensitivity, 0.2, 3.0);
        BaseSpeedPxPerSec = Math.Clamp(BaseSpeedPxPerSec, 300.0, 4000.0);
        ResponseCurveExponent = Math.Clamp(ResponseCurveExponent, 1.0, 3.5);
        PrecisionMultiplier = Math.Clamp(PrecisionMultiplier, 0.1, 0.9);
        FastMultiplier = Math.Clamp(FastMultiplier, 1.1, 4.0);
        ScrollSpeed = Math.Clamp(ScrollSpeed, 0.2, 4.0);
        GamepadIndex = Math.Clamp(GamepadIndex, -1, 3);
        Buttons ??= new ButtonMappingSettings();
    }

    public AppSettings Clone() => new()
    {
        Deadzone = Deadzone,
        Sensitivity = Sensitivity,
        BaseSpeedPxPerSec = BaseSpeedPxPerSec,
        ResponseCurveExponent = ResponseCurveExponent,
        PrecisionMultiplier = PrecisionMultiplier,
        FastMultiplier = FastMultiplier,
        ScrollSpeed = ScrollSpeed,
        InvertScrollY = InvertScrollY,
        GamepadIndex = GamepadIndex,
        AutoPauseInGameBar = AutoPauseInGameBar,
        AutoPauseOnKeyboard = AutoPauseOnKeyboard,
        StartBackToggleWhenDisabled = StartBackToggleWhenDisabled,
        Buttons = Buttons.Clone()
    };
}
