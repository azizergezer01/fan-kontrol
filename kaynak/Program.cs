using System;
using System.Diagnostics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;
using Microsoft.Win32;

[assembly: AssemblyTitle("Fan Kontrol")]

namespace FanKontrol
{
    /// <summary>
    /// Giriş noktası. Bağımsız değişkenler:
    ///   --tepsi          pencereyi açmadan, saatin yanında başla (Windows açılışı)
    ///   --kuruldu [no], --guncellendi [no]
    ///                    kurulumdan sonra: o numaralı süreç kapanınca başla ve durumu bildir
    ///   --kaldir        Windows'un "Yüklü uygulamalar" listesinden gelen kaldırma isteği
    ///   --bekci [no]     bkz. Bekci.cs
    /// </summary>
    static class Program
    {
        public const string InstalledArgument = "--kuruldu", UpdatedArgument = "--guncellendi";

        static readonly string ShowName = @"Local\FanKontrol.PencereyiGoster." + Installer.CurrentVersion;
        const string RelaunchName = @"Local\FanKontrol.YenidenAcilis";

        [STAThread]
        static void Main(string[] args)
        {
            // Çalışma klasörü kurulum klasörü olmasın, yoksa program kaldırılırken o klasör silinemez.
            Environment.CurrentDirectory = Environment.SystemDirectory;

            string command = args.Length > 0 ? args[0] : "";
            int id = 0;
            if (args.Length > 1) int.TryParse(args[1], out id);

            if (command == Watchdog.Argument) { Watchdog.Run(id); return; }
            if (command == InstalledArgument || command == UpdatedArgument) RunningCopy.WaitForExit(id, 15000);
            if (command == Installer.UninstallArgument) { Uninstall(); return; }
            if (ShowRunningCopy() || RunningCopy.RelaunchOutside(RelaunchName)) return;
            RunningCopy.Close();
            if (HandOverToInstalled()) return;

            bool first;
            using (new Mutex(false, RunningCopy.RunningName, out first))
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, ShowName))
            using (var quit = new EventWaitHandle(false, EventResetMode.AutoReset, RunningCopy.QuitName))
            {
                if (first) Run(show, quit, command);
                else show.Set();
            }
        }

        static void Run(EventWaitHandle show, EventWaitHandle quit, string command)
        {
            Watchdog.Start();

            var clock = Stopwatch.StartNew();
            using (var controller = new FanController(new ClevoHardware(), delegate { return clock.Elapsed.TotalSeconds; }))
            {
                // Beklenmedik bir hatada önce fanları bırak, sonra çök.
                AppDomain.CurrentDomain.UnhandledException += delegate { controller.Dispose(); };

                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.SessionEnding += delegate { controller.Dispose(); };    // Windows kapanıyor ya da oturum kapatılıyor
                app.Resources.MergedDictionaries.Add(Xaml.Load<ResourceDictionary>("Stil.xaml"));
                Theme.Apply(app.Resources);

                var window = new MainWindow(new Settings(), controller);
                using (new Tray(window))
                {
                    SystemEvents.PowerModeChanged += delegate(object sender, PowerModeChangedEventArgs e)
                    {
                        if (e.Mode == PowerModes.Suspend) controller.Suspend();
                        else if (e.Mode == PowerModes.Resume) controller.Resume();
                    };
                    SystemEvents.UserPreferenceChanged += delegate(object sender, UserPreferenceChangedEventArgs e)
                    {
                        if (e.Category == UserPreferenceCategory.General) app.Dispatcher.BeginInvoke(new Action(window.RefreshTheme));
                    };
                    ThreadPool.RegisterWaitForSingleObject(show,
                        delegate { app.Dispatcher.BeginInvoke(new Action(window.Open)); }, null, Timeout.Infinite, false);
                    ThreadPool.RegisterWaitForSingleObject(quit,
                        delegate { app.Dispatcher.BeginInvoke(new Action(window.Quit)); }, null, Timeout.Infinite, true);

                    controller.Start();
                    if (command == InstalledArgument) window.Flash("Kuruldu. Başlat menüsüne Fan Kontrol yazarak açabilirsin.");
                    if (command == UpdatedArgument) window.Flash("Güncellendi. Fan ayarların aynen duruyor.");
                    if (command != Installer.TrayArgument) window.Open();
                    app.Run();
                }
            }
        }

        static void Uninstall()
        {
            if (!MainWindow.ConfirmUninstall()) return;
            RunningCopy.Close();
            if (MainWindow.Try(Installer.Uninstall, "Kaldırma tamamlanamadı"))
                MessageBox.Show("Fan Kontrol kaldırıldı. Fanlar otomatikte.", "Fan Kontrol", MessageBoxButton.OK, MessageBoxImage.Information);
        }

        /// <summary>Bu sürüm zaten açıksa onun penceresini öne getirir.</summary>
        static bool ShowRunningCopy()
        {
            EventWaitHandle show;
            if (!EventWaitHandle.TryOpenExisting(ShowName, out show)) return false;
            AllowSetForegroundWindow(-1);
            show.Set();
            show.Dispose();
            return true;
        }

        /// <summary>Program kuruluysa hep kurulu kopya çalışır; bu dosya farklı bir sürümse önce kurulu olanı günceller.</summary>
        static bool HandOverToInstalled()
        {
            Version installed = Installer.InstalledVersion;
            if (Installer.IsInstalledCopy || installed == null) return false;
            if (installed == Installer.CurrentVersion) { Process.Start(Installer.InstalledExe); return true; }
            if (!Installer.TryUpdate()) return false;   // güncellenemiyorsa bu kopya kurulmadan çalışsın
            Process.Start(Installer.InstalledExe, UpdatedArgument + " " + Process.GetCurrentProcess().Id);
            return true;
        }

        [DllImport("user32.dll")]
        static extern bool AllowSetForegroundWindow(int processId);
    }
}
