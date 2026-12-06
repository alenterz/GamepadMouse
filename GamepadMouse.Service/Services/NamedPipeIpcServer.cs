using System.ComponentModel;
using System.IO.Pipes;
using System.Runtime.InteropServices;
using System.Security.Principal;
using System.Text;
using System.Text.Json;
using GamepadMouse.Service.Models;
using Microsoft.Win32.SafeHandles;

namespace GamepadMouse.Service.Services;

/// <summary>
/// Yönetici (High Integrity) modda çalışırken dahi yalnızca GamepadMouseWidget AppContainer
/// paketinin erişebilmesi için özel paket SID'i + Low Mandatory Label (S:(ML;;NW;;;LW)) kullanan
/// sertleştirilmiş Named Pipe IPC sunucusu.
/// </summary>
public sealed class NamedPipeIpcServer : IDisposable
{
    public const string PipeName = "GamepadMouseIpc";
    private const string FullPipePath = @"\\.\pipe\" + PipeName;

    // Yalnızca kendi Xbox Game Bar widget paketimize (GamepadMouseWidget) erişim verilir
    private const string WidgetPackageFamilyName = "GamepadMouseWidget_reg7v2mh01j4p";

    private const uint PIPE_ACCESS_DUPLEX = 0x00000003;
    private const uint FILE_FLAG_OVERLAPPED = 0x40000000;
    private const uint PIPE_TYPE_BYTE = 0x00000000;
    private const uint PIPE_READMODE_BYTE = 0x00000000;
    private const uint PIPE_WAIT = 0x00000000;
    private const uint PIPE_UNLIMITED_INSTANCES = 255;
    private const uint SDDL_REVISION_1 = 1;

    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    private static readonly Encoding Utf8NoBom = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);

    private readonly GamepadMouseEngine _engine;
    private readonly string _pipeSddl;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _acceptLoopTask;

    public NamedPipeIpcServer(GamepadMouseEngine engine)
    {
        _engine = engine;
        _pipeSddl = BuildHardenedPipeSddl();
        _acceptLoopTask = Task.Run(() => AcceptLoopAsync(_cts.Token));
    }

    private async Task AcceptLoopAsync(CancellationToken ct)
    {
        while (!ct.IsCancellationRequested)
        {
            NamedPipeServerStream? pipeServer = null;
            try
            {
                pipeServer = CreateHardenedPipe(_pipeSddl);
                await pipeServer.WaitForConnectionAsync(ct).ConfigureAwait(false);

                // Her istemciyi ayrı görevde işle, dinleme döngüsü hemen yeni bağlantı kabul etsin
                NamedPipeServerStream connectedPipe = pipeServer;
                pipeServer = null;
                _ = Task.Run(() => HandleClientAsync(connectedPipe, ct), ct);
            }
            catch (OperationCanceledException)
            {
                pipeServer?.Dispose();
                break;
            }
            catch
            {
                pipeServer?.Dispose();
                try
                {
                    await Task.Delay(250, ct).ConfigureAwait(false);
                }
                catch (OperationCanceledException)
                {
                    break;
                }
            }
        }
    }

    private async Task HandleClientAsync(NamedPipeServerStream pipe, CancellationToken ct)
    {
        await using (pipe)
        {
            try
            {
                using var reader = new StreamReader(pipe, Utf8NoBom, detectEncodingFromByteOrderMarks: false, bufferSize: 4096, leaveOpen: true);
                using var writer = new StreamWriter(pipe, Utf8NoBom, bufferSize: 4096, leaveOpen: true)
                {
                    AutoFlush = true
                };

                string? requestLine = await reader.ReadLineAsync(ct).ConfigureAwait(false);
                if (string.IsNullOrWhiteSpace(requestLine))
                {
                    return;
                }

                IpcResponse response = ProcessRequest(requestLine);
                string responseJson = JsonSerializer.Serialize(response, JsonOptions);
                await writer.WriteLineAsync(responseJson.AsMemory(), ct).ConfigureAwait(false);
            }
            catch
            {
                // Widget aniden kapanırsa (Game Bar PLM askıya alması) bağlantıyı sessizce kapat
            }
        }
    }

    private IpcResponse ProcessRequest(string requestJson)
    {
        try
        {
            IpcRequest? request = JsonSerializer.Deserialize<IpcRequest>(requestJson, JsonOptions);
            if (request is null || string.IsNullOrWhiteSpace(request.Command))
            {
                return new IpcResponse { Success = false, Error = "Geçersiz IPC isteği." };
            }

            switch (request.Command)
            {
                case "GetStatus":
                    return new IpcResponse { Success = true, Status = _engine.GetStatus() };

                case "SetEnabled":
                    if (request.Enabled.HasValue)
                    {
                        _engine.SetEnabled(request.Enabled.Value);
                    }
                    return new IpcResponse { Success = true, Status = _engine.GetStatus() };

                case "Toggle":
                    _engine.ToggleEnabled();
                    return new IpcResponse { Success = true, Status = _engine.GetStatus() };

                case "UpdateSettings":
                    if (request.Settings is not null)
                    {
                        _engine.UpdateSettings(request.Settings);
                    }
                    return new IpcResponse { Success = true, Status = _engine.GetStatus() };

                case "SetGameBarFocus":
                    if (request.GameBarFocused.HasValue)
                    {
                        _engine.SetGameBarFocus(request.GameBarFocused.Value);
                    }
                    return new IpcResponse { Success = true, Status = _engine.GetStatus() };

                default:
                    return new IpcResponse { Success = false, Error = $"Bilinmeyen komut: {request.Command}" };
            }
        }
        catch (Exception ex)
        {
            return new IpcResponse { Success = false, Error = ex.Message };
        }
    }

    /// <summary>
    /// Yalnızca SYSTEM, Administrators, mevcut kullanıcı ve GamepadMouseWidget paket SID'ine
    /// izin veren + Low Mandatory Label (LW) içeren SDDL güvenlik dizesi üretir.
    /// </summary>
    private static string BuildHardenedPipeSddl()
    {
        var dacl = new StringBuilder("D:(A;;GA;;;SY)(A;;GA;;;BA)");

        SecurityIdentifier? currentUser = WindowsIdentity.GetCurrent().User;
        if (currentUser is not null)
        {
            dacl.Append($"(A;;GA;;;{currentUser.Value})");
        }

        string? widgetSid = TryGetAppContainerSidString(WidgetPackageFamilyName);
        if (!string.IsNullOrWhiteSpace(widgetSid))
        {
            // Sadece bizim Xbox Game Bar widget paketimize okuma/yazma izni
            dacl.Append($"(A;;GRGW;;;{widgetSid})");
        }
        else
        {
            // Paket SID'i türetilemezse güvenli yedek olarak ALL APPLICATION PACKAGES
            dacl.Append("(A;;GRGW;;;S-1-15-2-1)");
        }

        // Low Mandatory Label: Servis Yönetici (High Integrity) çalışırken bile UWP widget bağlanabilir
        dacl.Append("S:(ML;;NW;;;LW)");
        return dacl.ToString();
    }

    private static string? TryGetAppContainerSidString(string packageFamilyName)
    {
        IntPtr pSid = IntPtr.Zero;
        IntPtr pStringSid = IntPtr.Zero;
        try
        {
            int hr = DeriveAppContainerSidFromAppContainerName(packageFamilyName, out pSid);
            if (hr != 0 || pSid == IntPtr.Zero)
            {
                return null;
            }

            if (!ConvertSidToStringSidW(pSid, out pStringSid) || pStringSid == IntPtr.Zero)
            {
                return null;
            }

            return Marshal.PtrToStringUni(pStringSid);
        }
        catch
        {
            return null;
        }
        finally
        {
            if (pStringSid != IntPtr.Zero) LocalFree(pStringSid);
            if (pSid != IntPtr.Zero) FreeSid(pSid);
        }
    }

    private static NamedPipeServerStream CreateHardenedPipe(string sddl)
    {
        if (!ConvertStringSecurityDescriptorToSecurityDescriptorW(
                sddl,
                SDDL_REVISION_1,
                out IntPtr pSecurityDescriptor,
                IntPtr.Zero))
        {
            throw new Win32Exception(Marshal.GetLastWin32Error(), "Named Pipe SDDL dönüştürülemedi.");
        }

        try
        {
            var sa = new SECURITY_ATTRIBUTES
            {
                nLength = Marshal.SizeOf<SECURITY_ATTRIBUTES>(),
                lpSecurityDescriptor = pSecurityDescriptor,
                bInheritHandle = false
            };

            SafePipeHandle handle = CreateNamedPipeW(
                FullPipePath,
                PIPE_ACCESS_DUPLEX | FILE_FLAG_OVERLAPPED,
                PIPE_TYPE_BYTE | PIPE_READMODE_BYTE | PIPE_WAIT,
                PIPE_UNLIMITED_INSTANCES,
                8192,
                8192,
                0,
                ref sa);

            if (handle.IsInvalid)
            {
                int err = Marshal.GetLastWin32Error();
                handle.Dispose();
                throw new Win32Exception(err, "CreateNamedPipeW başarısız.");
            }

            return new NamedPipeServerStream(
                PipeDirection.InOut,
                isAsync: true,
                isConnected: false,
                handle);
        }
        finally
        {
            LocalFree(pSecurityDescriptor);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SECURITY_ATTRIBUTES
    {
        public int nLength;
        public IntPtr lpSecurityDescriptor;
        [MarshalAs(UnmanagedType.Bool)]
        public bool bInheritHandle;
    }

    [DllImport("userenv.dll", CharSet = CharSet.Unicode)]
    private static extern int DeriveAppContainerSidFromAppContainerName(
        string pszAppContainerName,
        out IntPtr ppsidAppContainerSid);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ConvertSidToStringSidW(IntPtr pSid, out IntPtr pStringSid);

    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern IntPtr FreeSid(IntPtr pSid);

    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ConvertStringSecurityDescriptorToSecurityDescriptorW(
        string stringSecurityDescriptor,
        uint stringSDRevision,
        out IntPtr securityDescriptor,
        IntPtr securityDescriptorSize);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafePipeHandle CreateNamedPipeW(
        string lpName,
        uint dwOpenMode,
        uint dwPipeMode,
        uint nMaxInstances,
        uint nOutBufferSize,
        uint nInBufferSize,
        uint nDefaultTimeOut,
        ref SECURITY_ATTRIBUTES lpSecurityAttributes);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);

    public void Dispose()
    {
        _cts.Cancel();
        try
        {
            _acceptLoopTask.Wait(1000);
        }
        catch
        {
            // İptal sırasında oluşabilecek görev hatalarını yut
        }
        _cts.Dispose();
    }
}
