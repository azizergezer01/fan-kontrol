using System;
using System.Diagnostics;
using System.Threading;

namespace FanKontrol
{
    /// <summary>
    /// Programın yanında çalışan küçük ikinci süreç. Program çökerse ya da Görev Yöneticisi'nden
    /// kapatılırsa fanlar elle verilen hızda (belki %0'da) takılı kalmasın diye onları otomatiğe döndürür.
    /// </summary>
    static class Watchdog
    {
        public const string Argument = "--bekci";

        public static void Start()
        {
            Process.Start(new ProcessStartInfo(Installer.CurrentExe, Argument + " " + Process.GetCurrentProcess().Id)
            {
                UseShellExecute = false
            });
        }

        public static void Run(int programId)
        {
            RunningCopy.WaitForExit(programId, Timeout.Infinite);
            if (RunningCopy.Exists()) return;    // kapanıp yeniden açılmış; fanlar yeni kopyanın

            var hardware = new ClevoHardware();
            for (int attempt = 0; attempt < 10; attempt++)
            {
                try { hardware.SetAuto(true, true); return; }
                catch (FanHardwareException) { Thread.Sleep(500); }
            }
        }
    }
}
