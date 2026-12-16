using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Threading;

namespace FanKontrol
{
    /// <summary>Açık olan Fan Kontrol'ü bulma ve kapatma. Program ve kurulum dosyası birlikte kullanır.</summary>
    static class RunningCopy
    {
        public const string RunningName = @"Local\FanKontrol.Calisiyor";
        public const string QuitName = @"Local\FanKontrol.Kapan";

        public static bool Exists()
        {
            Mutex other;
            if (!Mutex.TryOpenExisting(RunningName, out other)) return false;
            other.Dispose();
            return true;
        }

        /// <summary>Açık kopyayı kapatır; kapanırken fanları otomatiğe bırakır.</summary>
        public static void Close()
        {
            EventWaitHandle quit;
            if (EventWaitHandle.TryOpenExisting(QuitName, out quit))
            {
                quit.Set();
                quit.Dispose();
                for (int i = 0; i < 50 && Exists(); i++) Thread.Sleep(100);
            }
            if (!Exists()) return;

            // 1.0 sürümü kapanma isteğini tanımıyor.
            int self = Process.GetCurrentProcess().Id;
            foreach (Process p in Process.GetProcessesByName("FanKontrol"))
            {
                if (p.Id == self) continue;
                try { p.Kill(); p.WaitForExit(3000); }
                catch (Win32Exception) { }              // o arada kendisi kapanmış
                catch (InvalidOperationException) { }
            }
        }

        public static void WaitForExit(int processId, int milliseconds)
        {
            try
            {
                using (Process p = Process.GetProcessById(processId)) p.WaitForExit(milliseconds);
            }
            catch (ArgumentException) { }   // çoktan kapanmış
        }

        /// <summary>
        /// Dosyaları yalıtan bir uygulamanın (ör. Claude) içinden açıldıysa ayarlar ve kurulum o uygulamanın
        /// özel klasörüne gider. O zaman exe kendini Windows Gezgini aracılığıyla, normal biçimde yeniden açar.
        /// </summary>
        public static bool RelaunchOutside(string eventName)
        {
            bool first;
            using (var arrived = new EventWaitHandle(false, EventResetMode.ManualReset, eventName, out first))
            {
                if (!first) { arrived.Set(); return false; }    // Gezgin'in açtığı kopya biziz
                if (!Installer.IsRedirected()) return false;
                Process.Start("explorer.exe", "\"" + Installer.CurrentExe + "\"");
                return arrived.WaitOne(15000);                  // açılamadıysa olduğu yerden sürdür
            }
        }
    }
}
