using System;
using System.Collections.Generic;
using System.IO;

namespace FanKontrol
{
    /// <summary>Kullanıcının ayarları. %APPDATA%\Fan Kontrol\ayarlar.txt içinde "ad=değer" satırları.</summary>
    public sealed class Settings
    {
        public static readonly string Folder =
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Fan Kontrol");

        public FanTarget Left = new FanTarget(false, 50), Right = new FanTarget(false, 50);
        public int LeftFan = 1;         // solda duran fanın numarası: 1 = işlemci fanı, 2 = ekran kartı fanı
        public bool SideVerified;       // sağ/sol testi yapıldı
        public bool Linked;             // kaydırıcılar birlikte
        public int CpuLimit = 95;       // ısı koruması, °C
        public bool InstallOffered, TrayHintShown;

        readonly string file;

        public Settings() : this(Path.Combine(Folder, "ayarlar.txt")) { }
        public Settings(string file) { this.file = file; Load(); }

        void Load()
        {
            var v = new Dictionary<string, int>();
            try
            {
                foreach (string line in File.ReadAllLines(file))
                {
                    int i = line.IndexOf('='), n;
                    if (i > 0 && int.TryParse(line.Substring(i + 1), out n)) v[line.Substring(0, i)] = n;
                }
            }
            catch (IOException) { return; }                 // ilk açılış: dosya yok, varsayılanlarla başla
            catch (UnauthorizedAccessException) { return; }

            Left = new FanTarget(Get(v, "solElle", 0) == 1, Get(v, "solYuzde", 50));
            Right = new FanTarget(Get(v, "sagElle", 0) == 1, Get(v, "sagYuzde", 50));
            LeftFan = Get(v, "solFan", 1) == 2 ? 2 : 1;
            SideVerified = Get(v, "tarafDogrulandi", 0) == 1;
            Linked = Get(v, "birlikte", 0) == 1;
            int limit = Get(v, "korumaSicakligi", 95);
            CpuLimit = limit == 85 || limit == 90 ? limit : 95;
            InstallOffered = Get(v, "kurulumSoruldu", 0) == 1;
            TrayHintShown = Get(v, "tepsiIpucuGosterildi", 0) == 1;
        }

        public void Save()
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                File.WriteAllLines(file, new[]
                {
                    "solElle=" + Bit(Left.Manual), "solYuzde=" + Left.Percent,
                    "sagElle=" + Bit(Right.Manual), "sagYuzde=" + Right.Percent,
                    "solFan=" + LeftFan, "tarafDogrulandi=" + Bit(SideVerified),
                    "birlikte=" + Bit(Linked), "korumaSicakligi=" + CpuLimit,
                    "kurulumSoruldu=" + Bit(InstallOffered), "tepsiIpucuGosterildi=" + Bit(TrayHintShown)
                });
            }
            catch (IOException) { }                         // kaydedilemese de fan kontrolü sürmeli
            catch (UnauthorizedAccessException) { }
        }

        static int Get(Dictionary<string, int> v, string key, int fallback)
        {
            int n;
            return v.TryGetValue(key, out n) ? n : fallback;
        }

        static string Bit(bool b) { return b ? "1" : "0"; }
    }
}
