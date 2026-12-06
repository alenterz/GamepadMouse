using GamepadMouse.Service.Native;

namespace GamepadMouse.Service;

internal static class Program
{
    private const string SingleInstanceMutexName = @"Local\GamepadMouseService_SingleInstance";

    [STAThread]
    private static void Main()
    {
        Mutex? mutex = null;
        try
        {
            mutex = new Mutex(initiallyOwned: true, SingleInstanceMutexName, out bool isNewInstance);
            if (!isNewInstance)
            {
                // Servis zaten arka planda çalışıyor
                mutex.Dispose();
                return;
            }
        }
        catch (UnauthorizedAccessException)
        {
            // Yönetici yetkili örnek zaten çalışıyor; normal yetkili yedek kopya sessizce kapanır
            return;
        }

        using (mutex)
        {
            ApplicationConfiguration.Initialize();

            if (!XInputNative.IsAvailable)
            {
                MessageBox.Show(
                    "Sistemde XInput DLL (xinput1_4.dll / xinput1_3.dll / xinput9_1_0.dll) bulunamadı.",
                    "GamepadMouse Servisi",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error);
                return;
            }

            Application.Run(new TrayApplicationContext());
        }
    }
}
