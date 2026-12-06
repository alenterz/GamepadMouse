using System;
using System.IO;
using System.IO.Pipes;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using GamepadMouse.Widget.Models;
using Windows.Data.Json;

namespace GamepadMouse.Widget.Services
{
    /// <summary>
    /// UWP sandbox içerisinden Win32 arka plan servisine Named Pipe üzerinden JSON komutları gönderir.
    /// Widget hiçbir fare/klavye enjeksiyonu (InputInjector) yapmaz; tüm kontrol servistedir.
    /// </summary>
    public sealed class PipeIpcClient
    {
        private const string PipeName = "GamepadMouseIpc";
        private const int ConnectTimeoutMs = 700;
        private static readonly Encoding Utf8NoBom = new UTF8Encoding(false);

        public Task<IpcResponseDto> GetStatusAsync()
        {
            var req = new JsonObject();
            req["Command"] = JsonValue.CreateStringValue("GetStatus");
            return SendRequestAsync(req);
        }

        public Task<IpcResponseDto> SetEnabledAsync(bool enabled)
        {
            var req = new JsonObject();
            req["Command"] = JsonValue.CreateStringValue("SetEnabled");
            req["Enabled"] = JsonValue.CreateBooleanValue(enabled);
            return SendRequestAsync(req);
        }

        public Task<IpcResponseDto> UpdateSettingsAsync(AppSettingsDto settings)
        {
            var req = new JsonObject();
            req["Command"] = JsonValue.CreateStringValue("UpdateSettings");
            req["Settings"] = settings.ToJsonObject();
            return SendRequestAsync(req);
        }

        public Task<IpcResponseDto> SetGameBarFocusAsync(bool focused)
        {
            var req = new JsonObject();
            req["Command"] = JsonValue.CreateStringValue("SetGameBarFocus");
            req["GameBarFocused"] = JsonValue.CreateBooleanValue(focused);
            return SendRequestAsync(req);
        }

        private static async Task<IpcResponseDto> SendRequestAsync(JsonObject requestObj)
        {
            try
            {
                using (var pipe = new NamedPipeClientStream(".", PipeName, PipeDirection.InOut, PipeOptions.Asynchronous))
                using (var cts = new CancellationTokenSource(ConnectTimeoutMs))
                {
                    await pipe.ConnectAsync(ConnectTimeoutMs, cts.Token).ConfigureAwait(false);

                    using (var writer = new StreamWriter(pipe, Utf8NoBom, 4096, true) { AutoFlush = true })
                    using (var reader = new StreamReader(pipe, Utf8NoBom, false, 4096, true))
                    {
                        await writer.WriteLineAsync(requestObj.Stringify()).ConfigureAwait(false);
                        string responseLine = await reader.ReadLineAsync().ConfigureAwait(false);
                        return IpcResponseDto.Parse(responseLine);
                    }
                }
            }
            catch (TimeoutException)
            {
                return new IpcResponseDto { Success = false, Error = "Arka plan servisine ulaşılamadı (zaman aşımı)." };
            }
            catch (UnauthorizedAccessException)
            {
                return new IpcResponseDto { Success = false, Error = "Named Pipe erişim izni reddedildi." };
            }
            catch (Exception ex)
            {
                return new IpcResponseDto { Success = false, Error = ex.Message };
            }
        }
    }
}
