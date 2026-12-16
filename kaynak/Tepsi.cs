using System;
using System.Drawing;
using System.Reflection;
using System.Windows.Forms;

namespace FanKontrol
{
    /// <summary>Saatin yanındaki simge: pencere kapalıyken de değerleri gösterir ve hazır hızlara geçirir.</summary>
    sealed class Tray : IDisposable
    {
        readonly MainWindow window;
        readonly NotifyIcon icon;
        readonly MenuItem auto;
        readonly MenuItem[] presets;

        public Tray(MainWindow window)
        {
            this.window = window;
            auto = new MenuItem("Otomatik", delegate { window.SetBoth(false, 0); });
            presets = Array.ConvertAll(Preset.All, delegate(Preset p)
            {
                return new MenuItem(p.Name + " %" + p.Percent, delegate { window.SetBoth(true, p.Percent); });
            });

            var menu = new ContextMenu();
            menu.MenuItems.Add(new MenuItem("Fan Kontrol'ü aç", delegate { window.Open(); }) { DefaultItem = true });
            menu.MenuItems.Add("-");
            menu.MenuItems.Add(auto);
            menu.MenuItems.AddRange(presets);
            menu.MenuItems.Add("-");
            if (Installer.IsInstalledCopy)
                menu.MenuItems.Add("Bilgisayardan kaldır…", delegate { window.Uninstall(); });
            menu.MenuItems.Add("Programı kapat", delegate { window.Quit(); });

            icon = new NotifyIcon { ContextMenu = menu };
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("simge.ico"))
                icon.Icon = new Icon(s, SystemInformation.SmallIconSize);
            icon.MouseClick += delegate(object sender, MouseEventArgs e) { if (e.Button == MouseButtons.Left) window.Open(); };
            icon.BalloonTipClicked += delegate { window.Open(); };
            Refresh();
            icon.Visible = true;

            window.Changed += Refresh;
            window.FirstHidden += delegate
            {
                icon.ShowBalloonTip(10000, "Fan Kontrol arkada çalışıyor",
                    "Fanlar ayarladığın gibi kalır. Saatin yanındaki simgeye tıklayınca pencere geri gelir.", ToolTipIcon.None);
            };
        }

        void Refresh()
        {
            auto.Checked = window.IsBoth(false, 0);
            for (int i = 0; i < presets.Length; i++) presets[i].Checked = window.IsBoth(true, Preset.All[i].Percent);

            // Windows bu yazıda en çok 63 karaktere izin veriyor.
            FanStatus s = window.Last.Status;
            string text = window.Last.Connected
                ? "Sol " + Short(window.Settings.Left) + " · Sağ " + Short(window.Settings.Right)
                    + "\nİşlemci " + s.CpuTemp + "° · Ekran kartı " + s.GpuTemp + "°"
                : "Fan Kontrol: fanlara ulaşılamıyor";
            if (icon.Text != text) icon.Text = text;
        }

        static string Short(FanTarget t) { return t.Manual ? "%" + t.Percent : "otomatik"; }

        public void Dispose()
        {
            icon.Visible = false;
            icon.Dispose();
        }
    }
}
