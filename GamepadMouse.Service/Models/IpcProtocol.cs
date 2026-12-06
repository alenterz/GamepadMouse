namespace GamepadMouse.Service.Models;

/// <summary>
/// Named Pipe üzerinden Game Bar widget'ından gelen JSON komut isteği.
/// </summary>
public sealed class IpcRequest
{
    public string Command { get; set; } = string.Empty;
    public bool? Enabled { get; set; }
    public bool? GameBarFocused { get; set; }
    public AppSettings? Settings { get; set; }
}

/// <summary>
/// Servisin anlık çalışma durumu.
/// </summary>
public sealed class IpcStatus
{
    public bool Enabled { get; set; }
    public bool GamepadConnected { get; set; }
    public int ActiveGamepadIndex { get; set; } = -1;
    public int[] ConnectedSlots { get; set; } = Array.Empty<int>();
    public bool GameBarPaused { get; set; }
    public bool KeyboardPaused { get; set; }
    public string SpeedMode { get; set; } = "Normal";
    public AppSettings Settings { get; set; } = new();
}

/// <summary>
/// Servisin widget'a döndürdüğü JSON yanıt zarfı.
/// </summary>
public sealed class IpcResponse
{
    public bool Success { get; set; }
    public string? Error { get; set; }
    public IpcStatus? Status { get; set; }
}
