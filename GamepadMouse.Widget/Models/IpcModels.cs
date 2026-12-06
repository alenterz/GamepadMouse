using System;
using System.Collections.Generic;
using Windows.Data.Json;

namespace GamepadMouse.Widget.Models
{
    /// <summary>
    /// Arka plan servisiyle birebir uyumlu tuş eşleme ayarları.
    /// </summary>
    public sealed class ButtonMappingDto
    {
        public string A { get; set; } = "LeftClick";
        public string B { get; set; } = "RightClick";
        public string X { get; set; } = "MiddleClick";
        public string Y { get; set; } = "ToggleKeyboard";
        public string LB { get; set; } = "BrowserBack";
        public string RB { get; set; } = "BrowserForward";

        public JsonObject ToJsonObject()
        {
            var obj = new JsonObject();
            obj["A"] = JsonValue.CreateStringValue(A ?? "LeftClick");
            obj["B"] = JsonValue.CreateStringValue(B ?? "RightClick");
            obj["X"] = JsonValue.CreateStringValue(X ?? "MiddleClick");
            obj["Y"] = JsonValue.CreateStringValue(Y ?? "None");
            obj["LB"] = JsonValue.CreateStringValue(LB ?? "BrowserBack");
            obj["RB"] = JsonValue.CreateStringValue(RB ?? "BrowserForward");
            return obj;
        }

        public static ButtonMappingDto FromJsonObject(JsonObject obj)
        {
            var dto = new ButtonMappingDto();
            if (obj == null) return dto;

            dto.A = GetString(obj, "A", dto.A);
            dto.B = GetString(obj, "B", dto.B);
            dto.X = GetString(obj, "X", dto.X);
            dto.Y = GetString(obj, "Y", dto.Y);
            dto.LB = GetString(obj, "LB", dto.LB);
            dto.RB = GetString(obj, "RB", dto.RB);
            return dto;
        }

        private static string GetString(JsonObject obj, string key, string fallback)
        {
            return obj.ContainsKey(key) && obj[key].ValueType == JsonValueType.String
                ? obj[key].GetString()
                : fallback;
        }
    }

    /// <summary>
    /// Widget ve servis arasında paylaşılan ayar modeli.
    /// </summary>
    public sealed class AppSettingsDto
    {
        public double Deadzone { get; set; } = 0.15;
        public double Sensitivity { get; set; } = 1.0;
        public double BaseSpeedPxPerSec { get; set; } = 1400.0;
        public double ResponseCurveExponent { get; set; } = 2.2;
        public double PrecisionMultiplier { get; set; } = 0.35;
        public double FastMultiplier { get; set; } = 2.2;
        public double ScrollSpeed { get; set; } = 1.0;
        public bool InvertScrollY { get; set; } = false;
        public int GamepadIndex { get; set; } = -1;
        public bool AutoPauseInGameBar { get; set; } = true;
        public bool AutoPauseOnKeyboard { get; set; } = true;
        public bool StartBackToggleWhenDisabled { get; set; } = true;
        public ButtonMappingDto Buttons { get; set; } = new ButtonMappingDto();

        public JsonObject ToJsonObject()
        {
            var obj = new JsonObject();
            obj["Deadzone"] = JsonValue.CreateNumberValue(Deadzone);
            obj["Sensitivity"] = JsonValue.CreateNumberValue(Sensitivity);
            obj["BaseSpeedPxPerSec"] = JsonValue.CreateNumberValue(BaseSpeedPxPerSec);
            obj["ResponseCurveExponent"] = JsonValue.CreateNumberValue(ResponseCurveExponent);
            obj["PrecisionMultiplier"] = JsonValue.CreateNumberValue(PrecisionMultiplier);
            obj["FastMultiplier"] = JsonValue.CreateNumberValue(FastMultiplier);
            obj["ScrollSpeed"] = JsonValue.CreateNumberValue(ScrollSpeed);
            obj["InvertScrollY"] = JsonValue.CreateBooleanValue(InvertScrollY);
            obj["GamepadIndex"] = JsonValue.CreateNumberValue(GamepadIndex);
            obj["AutoPauseInGameBar"] = JsonValue.CreateBooleanValue(AutoPauseInGameBar);
            obj["AutoPauseOnKeyboard"] = JsonValue.CreateBooleanValue(AutoPauseOnKeyboard);
            obj["StartBackToggleWhenDisabled"] = JsonValue.CreateBooleanValue(StartBackToggleWhenDisabled);
            obj["Buttons"] = (Buttons ?? new ButtonMappingDto()).ToJsonObject();
            return obj;
        }

        public static AppSettingsDto FromJsonObject(JsonObject obj)
        {
            var dto = new AppSettingsDto();
            if (obj == null) return dto;

            dto.Deadzone = GetNumber(obj, "Deadzone", dto.Deadzone);
            dto.Sensitivity = GetNumber(obj, "Sensitivity", dto.Sensitivity);
            dto.BaseSpeedPxPerSec = GetNumber(obj, "BaseSpeedPxPerSec", dto.BaseSpeedPxPerSec);
            dto.ResponseCurveExponent = GetNumber(obj, "ResponseCurveExponent", dto.ResponseCurveExponent);
            dto.PrecisionMultiplier = GetNumber(obj, "PrecisionMultiplier", dto.PrecisionMultiplier);
            dto.FastMultiplier = GetNumber(obj, "FastMultiplier", dto.FastMultiplier);
            dto.ScrollSpeed = GetNumber(obj, "ScrollSpeed", dto.ScrollSpeed);
            dto.InvertScrollY = GetBool(obj, "InvertScrollY", dto.InvertScrollY);
            dto.GamepadIndex = (int)Math.Round(GetNumber(obj, "GamepadIndex", dto.GamepadIndex));
            dto.AutoPauseInGameBar = GetBool(obj, "AutoPauseInGameBar", dto.AutoPauseInGameBar);
            dto.AutoPauseOnKeyboard = GetBool(obj, "AutoPauseOnKeyboard", dto.AutoPauseOnKeyboard);
            dto.StartBackToggleWhenDisabled = GetBool(obj, "StartBackToggleWhenDisabled", dto.StartBackToggleWhenDisabled);

            if (obj.ContainsKey("Buttons") && obj["Buttons"].ValueType == JsonValueType.Object)
            {
                dto.Buttons = ButtonMappingDto.FromJsonObject(obj["Buttons"].GetObject());
            }

            return dto;
        }

        private static double GetNumber(JsonObject obj, string key, double fallback)
        {
            return obj.ContainsKey(key) && obj[key].ValueType == JsonValueType.Number
                ? obj[key].GetNumber()
                : fallback;
        }

        private static bool GetBool(JsonObject obj, string key, bool fallback)
        {
            return obj.ContainsKey(key) && obj[key].ValueType == JsonValueType.Boolean
                ? obj[key].GetBoolean()
                : fallback;
        }
    }

    /// <summary>
    /// Arka plan servisinden dönen anlık durum bilgisi.
    /// </summary>
    public sealed class ServiceStatusDto
    {
        public bool Enabled { get; set; }
        public bool GamepadConnected { get; set; }
        public int ActiveGamepadIndex { get; set; } = -1;
        public List<int> ConnectedSlots { get; set; } = new List<int>();
        public bool GameBarPaused { get; set; }
        public bool KeyboardPaused { get; set; }
        public string SpeedMode { get; set; } = "Normal";
        public AppSettingsDto Settings { get; set; } = new AppSettingsDto();

        public static ServiceStatusDto FromJsonObject(JsonObject obj)
        {
            var status = new ServiceStatusDto();
            if (obj == null) return status;

            if (obj.ContainsKey("Enabled") && obj["Enabled"].ValueType == JsonValueType.Boolean)
                status.Enabled = obj["Enabled"].GetBoolean();

            if (obj.ContainsKey("GamepadConnected") && obj["GamepadConnected"].ValueType == JsonValueType.Boolean)
                status.GamepadConnected = obj["GamepadConnected"].GetBoolean();

            if (obj.ContainsKey("ActiveGamepadIndex") && obj["ActiveGamepadIndex"].ValueType == JsonValueType.Number)
                status.ActiveGamepadIndex = (int)obj["ActiveGamepadIndex"].GetNumber();

            if (obj.ContainsKey("GameBarPaused") && obj["GameBarPaused"].ValueType == JsonValueType.Boolean)
                status.GameBarPaused = obj["GameBarPaused"].GetBoolean();

            if (obj.ContainsKey("KeyboardPaused") && obj["KeyboardPaused"].ValueType == JsonValueType.Boolean)
                status.KeyboardPaused = obj["KeyboardPaused"].GetBoolean();

            if (obj.ContainsKey("SpeedMode") && obj["SpeedMode"].ValueType == JsonValueType.String)
                status.SpeedMode = obj["SpeedMode"].GetString();

            if (obj.ContainsKey("ConnectedSlots") && obj["ConnectedSlots"].ValueType == JsonValueType.Array)
            {
                JsonArray arr = obj["ConnectedSlots"].GetArray();
                foreach (IJsonValue item in arr)
                {
                    if (item.ValueType == JsonValueType.Number)
                    {
                        status.ConnectedSlots.Add((int)item.GetNumber());
                    }
                }
            }

            if (obj.ContainsKey("Settings") && obj["Settings"].ValueType == JsonValueType.Object)
            {
                status.Settings = AppSettingsDto.FromJsonObject(obj["Settings"].GetObject());
            }

            return status;
        }
    }

    /// <summary>
    /// Named Pipe yanıt modeli.
    /// </summary>
    public sealed class IpcResponseDto
    {
        public bool Success { get; set; }
        public string Error { get; set; }
        public ServiceStatusDto Status { get; set; }

        public static IpcResponseDto Parse(string jsonText)
        {
            if (string.IsNullOrWhiteSpace(jsonText))
            {
                return new IpcResponseDto { Success = false, Error = "Boş yanıt alındı." };
            }

            JsonObject root = JsonObject.Parse(jsonText);
            var response = new IpcResponseDto
            {
                Success = root.ContainsKey("Success") && root["Success"].ValueType == JsonValueType.Boolean && root["Success"].GetBoolean(),
                Error = root.ContainsKey("Error") && root["Error"].ValueType == JsonValueType.String ? root["Error"].GetString() : null
            };

            if (root.ContainsKey("Status") && root["Status"].ValueType == JsonValueType.Object)
            {
                response.Status = ServiceStatusDto.FromJsonObject(root["Status"].GetObject());
            }

            return response;
        }
    }
}
