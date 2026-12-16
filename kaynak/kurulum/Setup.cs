using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media.Imaging;

[assembly: AssemblyTitle("Fan Kontrol Kurulumu")]

namespace FanKontrol
{
    /// <summary>Tek dosyalık kurulum: içindeki FanKontrol.exe'yi kurar ya da kurulu olanı günceller, sonra açar.</summary>
    static class Setup
    {
        static Window window;

        [STAThread]
        static void Main()
        {
            if (RunningCopy.RelaunchOutside(@"Local\FanKontrol.SetupYenidenAcilis")) return;
            Installer.OpenProgram = delegate { return Resource("FanKontrol.exe"); };

            var app = new Application();
            app.Resources.MergedDictionaries.Add(Xaml.Load<ResourceDictionary>("Stil.xaml"));
            Theme.Apply(app.Resources);
            window = Xaml.Load<Window>("Setup.xaml");
            window.SourceInitialized += delegate { Theme.ApplyTitleBar(window); };
            Fill();
            app.Run(window);
        }

        static void Fill()
        {
            using (Stream s = Resource("simge.ico"))
            {
                BitmapFrame best = null;
                foreach (BitmapFrame f in BitmapDecoder.Create(s, BitmapCreateOptions.None, BitmapCacheOption.OnLoad).Frames)
                    if (best == null || f.PixelWidth > best.PixelWidth) best = f;
                Find<Image>("Simge").Source = best;
                window.Icon = best;
            }

            Version installed = Installer.InstalledVersion;
            bool update = installed != null, newer = update && installed > Installer.CurrentVersion;
            string version = Installer.CurrentVersion.ToString(2);
            Find<TextBlock>("Surum").Text = "Sürüm " + version;
            Find<TextBlock>("Baslik").Text = newer ? "Daha yeni sürüm kurulu" : update ? "Fan Kontrol'ü güncelle" : "Fan Kontrol'ü kur";
            Find<TextBlock>("Aciklama").Text =
                newer ? "Bilgisayarında Fan Kontrol " + installed.ToString(2) + " var. Bu dosya daha eski olduğu için bir şey değiştirmeyecek."
                : update ? "Kurulu sürüm: " + installed.ToString(2) + ". Fan ayarların korunur. Program açıksa birkaç saniyeliğine kapanıp yeniden açılır."
                : "Sağ ve sol fanın hızını ayrı ayrı ayarlarsın. Yönetici izni gerekmez.";

            var desktop = Find<CheckBox>("Masaustu");
            var autoStart = Find<CheckBox>("Acilis");
            desktop.IsChecked = !update || Installer.HasDesktopShortcut;
            autoStart.IsChecked = !update || Installer.AutoStart;
            if (newer) Find<StackPanel>("Secenekler").Visibility = Visibility.Collapsed;

            try { new ClevoHardware().Read(); }
            catch (FanHardwareException)
            {
                var warning = Find<TextBlock>("Uyari");
                warning.Text = "Bu bilgisayarın fanlarına ulaşılamadı. Program yalnızca Acpi Bridge sürücüsü kurulu Monster ve Clevo dizüstülerde çalışır.";
                warning.Visibility = Visibility.Visible;
            }

            var install = Find<Button>("Kur");
            install.Content = newer ? "Programı aç" : update ? "Güncelle" : "Kur";
            install.Click += delegate
            {
                if (newer) { Process.Start(Installer.InstalledExe); window.Close(); return; }
                install.IsEnabled = false;
                if (Install(desktop.IsChecked == true, autoStart.IsChecked == true, update)) window.Close();
                else install.IsEnabled = true;
            };
            Find<Button>("Vazgec").Click += delegate { window.Close(); };
        }

        static bool Install(bool desktop, bool autoStart, bool update)
        {
            bool wasRunning = RunningCopy.Exists();
            try
            {
                RunningCopy.Close();
                Installer.Install(desktop, autoStart);
            }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is UnauthorizedAccessException || ex is SecurityException || ex is COMException)) throw;
                MessageBox.Show(window, "Kurulum yapılamadı.\n\n" + ex.Message, "Fan Kontrol Kurulumu", MessageBoxButton.OK, MessageBoxImage.Warning);
                // Kapattığımız program eski haliyle duruyorsa fanlar ayarsız kalmasın.
                if (wasRunning && File.Exists(Installer.InstalledExe)) Process.Start(Installer.InstalledExe, Installer.TrayArgument);
                return false;
            }
            Process.Start(Installer.InstalledExe, (update ? "--guncellendi " : "--kuruldu ") + Process.GetCurrentProcess().Id);
            return true;
        }

        static Stream Resource(string name) { return Assembly.GetExecutingAssembly().GetManifestResourceStream(name); }

        static T Find<T>(string name) where T : class { return (T)window.FindName(name); }
    }
}
