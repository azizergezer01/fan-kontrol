using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Text;
using System.Threading;
using Microsoft.Win32;
using Microsoft.Win32.SafeHandles;

namespace FanKontrol
{
    /// <summary>
    /// Programı kullanıcının kendi program klasörüne kopyalar, kısayolları ve açılışta başlamayı ayarlar.
    /// Yönetici izni gerektirmez; yalnızca bu Windows kullanıcısını etkiler.
    /// </summary>
    public static class Installer
    {
        const string Name = "Fan Kontrol";
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\" + Name;
        public const string TrayArgument = "--tepsi", UninstallArgument = "--kaldir";

        /// <summary>Kurulacak programın içeriği. Kurulum dosyası burayı kendi içine gömülü programla değiştirir.</summary>
        public static Func<Stream> OpenProgram = delegate { return File.OpenRead(CurrentExe); };

        static string Special(Environment.SpecialFolder f) { return Environment.GetFolderPath(f); }

        static readonly string folder = Path.Combine(Special(Environment.SpecialFolder.LocalApplicationData), "Programs", Name);
        static readonly string[] shortcuts =
        {
            Path.Combine(Special(Environment.SpecialFolder.DesktopDirectory), Name + ".lnk"),
            Path.Combine(Special(Environment.SpecialFolder.Programs), Name + ".lnk")
        };

        public static readonly string InstalledExe = Path.Combine(folder, "FanKontrol.exe");
        public static string CurrentExe { get { return Assembly.GetExecutingAssembly().Location; } }

        /// <summary>Çalışan kopya, kurulu kopyanın kendisi mi?</summary>
        public static bool IsInstalledCopy
        {
            get { return string.Equals(CurrentExe, InstalledExe, StringComparison.OrdinalIgnoreCase); }
        }

        public static readonly Version CurrentVersion = Assembly.GetExecutingAssembly().GetName().Version;

        /// <summary>Kurulu kopyanın sürümü; program kurulu değilse null.</summary>
        public static Version InstalledVersion
        {
            get
            {
                try { return AssemblyName.GetAssemblyName(InstalledExe).Version; }
                catch (IOException) { return null; }
                catch (BadImageFormatException) { return new Version(0, 0); }   // bozulmuş dosya: üzerine yazılsın
            }
        }

        public static bool AutoStart
        {
            get
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKey))
                    return key != null && key.GetValue(Name) != null;
            }
            set
            {
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKey))
                {
                    if (value) key.SetValue(Name, "\"" + InstalledExe + "\" " + TrayArgument);
                    else key.DeleteValue(Name, false);
                }
            }
        }

        public static bool HasDesktopShortcut { get { return File.Exists(shortcuts[0]); } }

        public static void Install(bool desktop, bool autoStart)
        {
            Directory.CreateDirectory(folder);
            WriteProgram();
            CreateShortcut(shortcuts[1]);
            if (desktop) CreateShortcut(shortcuts[0]); else File.Delete(shortcuts[0]);
            AutoStart = autoStart;
            Register();
        }

        /// <summary>Önce yanına yazar, sonra yer değiştirir: yarıda kalan bir kopyalama kurulu programı bozmasın.</summary>
        static void WriteProgram()
        {
            string fresh = InstalledExe + ".yeni";
            using (Stream from = OpenProgram())
            using (Stream to = File.Create(fresh)) from.CopyTo(to);
            for (int attempt = 0; ; attempt++)
            {
                try { File.Delete(InstalledExe); File.Move(fresh, InstalledExe); return; }
                catch (Exception ex)    // kapanmakta olan eski kopya dosyayı bir an daha tutabilir
                {
                    if (!(ex is IOException || ex is UnauthorizedAccessException) || attempt == 30) throw;
                }
                Thread.Sleep(100);
            }
        }

        /// <summary>Windows'un "Yüklü uygulamalar" listesine ekler.</summary>
        static void Register()
        {
            using (RegistryKey key = Registry.CurrentUser.CreateSubKey(UninstallKey))
            {
                key.SetValue("DisplayName", Name);
                key.SetValue("DisplayVersion", CurrentVersion.ToString(2));
                key.SetValue("DisplayIcon", InstalledExe);
                key.SetValue("InstallLocation", folder);
                key.SetValue("UninstallString", "\"" + InstalledExe + "\" " + UninstallArgument);
                key.SetValue("EstimatedSize", (int)(new FileInfo(InstalledExe).Length / 1024), RegistryValueKind.DWord);
                key.SetValue("NoModify", 1, RegistryValueKind.DWord);
                key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
            }
        }

        /// <summary>Kurulu programı bu dosyayla değiştirir. Kısayollara ve açılış ayarına dokunmaz.</summary>
        public static bool TryUpdate()
        {
            try { WriteProgram(); Register(); return true; }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        public static void Uninstall()
        {
            AutoStart = false;
            Registry.CurrentUser.DeleteSubKey(UninstallKey, false);
            foreach (string path in shortcuts) File.Delete(path);
            if (Directory.Exists(Settings.Folder)) Directory.Delete(Settings.Folder, true);
            if (!File.Exists(InstalledExe)) return;
            // Çalışan bir exe silinemez ama taşınabilir: geçici klasöre al, oradan Windows temizler.
            File.Move(InstalledExe, Path.Combine(Path.GetTempPath(), "FanKontrol-" + Guid.NewGuid().ToString("N") + ".tmp"));
            Directory.Delete(folder, true);
        }

        /// <summary>
        /// Program, dosyaları yalıtan bir uygulamanın (ör. Claude masaüstü uygulaması) içinden açıldıysa
        /// AppData'ya yazılanlar o uygulamanın özel kopyasına gider; kurulum gerçekte yapılmamış olur.
        /// </summary>
        public static bool IsRedirected()
        {
            string probe = Path.Combine(Special(Environment.SpecialFolder.LocalApplicationData), "fk-" + Guid.NewGuid().ToString("N"));
            try
            {
                using (var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None, 1, FileOptions.DeleteOnClose))
                {
                    var real = new StringBuilder(1024);
                    if (GetFinalPathNameByHandle(stream.SafeFileHandle, real, (uint)real.Capacity, 0) == 0) return false;
                    return real.ToString().IndexOf(@"\AppData\Local\Packages\", StringComparison.OrdinalIgnoreCase) >= 0;
                }
            }
            catch (IOException) { return false; }
            catch (UnauthorizedAccessException) { return false; }
        }

        static void CreateShortcut(string path)
        {
            var link = (IShellLinkW)new ShellLink();
            link.SetPath(InstalledExe);
            link.SetWorkingDirectory(folder);
            link.SetDescription("Sağ ve sol fan hızını ayarla");
            ((IPersistFile)link).Save(path, true);
            Marshal.FinalReleaseComObject(link);
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "GetFinalPathNameByHandleW")]
        static extern uint GetFinalPathNameByHandle(SafeFileHandle file, StringBuilder path, uint size, uint flags);

        [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
        class ShellLink { }

        [ComImport, InterfaceType(ComInterfaceType.InterfaceIsIUnknown), Guid("000214F9-0000-0000-C000-000000000046")]
        interface IShellLinkW
        {
            void GetPath([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int size, IntPtr data, uint flags);
            void GetIDList(out IntPtr list);
            void SetIDList(IntPtr list);
            void GetDescription([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder text, int size);
            void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
            void GetWorkingDirectory([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder dir, int size);
            void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
            void GetArguments([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder args, int size);
            void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string args);
            void GetHotkey(out short hotkey);
            void SetHotkey(short hotkey);
            void GetShowCmd(out int command);
            void SetShowCmd(int command);
            void GetIconLocation([Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder path, int size, out int index);
            void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string path, int index);
            void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string path, uint reserved);
            void Resolve(IntPtr window, uint flags);
            void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
        }
    }
}
