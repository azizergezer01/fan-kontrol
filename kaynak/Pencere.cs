using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace FanKontrol
{
    /// <summary>İki fana birden uygulanan hazır hız.</summary>
    struct Preset
    {
        public readonly string Name;
        public readonly int Percent;

        Preset(string name, int percent) { Name = name; Percent = percent; }

        public static readonly Preset[] All =
        {
            new Preset("Sessiz", 30), new Preset("Dengeli", 50), new Preset("Güçlü", 75), new Preset("Tam güç", 100)
        };
    }

    /// <summary>Ana pencere: soğutma şeması, iki fan paneli, hazır ayarlar ve durum satırı.</summary>
    sealed class MainWindow
    {
        static readonly int[] cpuLimits = { 85, 90, 95 };

        readonly Window window = Xaml.Load<Window>("Pencere.xaml");
        readonly Settings settings;
        readonly FanController controller;

        readonly FanPanel left, right;
        readonly Rotor leftRotor = new Rotor(), rightRotor = new Rotor();
        readonly List<Button> presetButtons = new List<Button>();
        readonly DispatcherTimer saveTimer, flashTimer, testTimer, animation;
        readonly Stopwatch clock = Stopwatch.StartNew();
        double lastFrame;

        FanSnapshot last = new FanSnapshot();
        bool testing, testPostponed, quitting;
        string flash;       // birkaç saniye görünüp kaybolan ileti

        /// <summary>Ayarlar ya da okunan değerler değişti.</summary>
        public event Action Changed;
        /// <summary>Pencere ilk kez ✕ ile kapatıldı; program arkada sürüyor.</summary>
        public event Action FirstHidden;

        public Settings Settings { get { return settings; } }
        public FanSnapshot Last { get { return last; } }

        public MainWindow(Settings settings, FanController controller)
        {
            this.settings = settings;
            this.controller = controller;

            left = new FanPanel(Find<Border>("SolFan"), "Sol fan", "Sol fanı", "Sol");
            right = new FanPanel(Find<Border>("SagFan"), "Sağ fan", "Sağ fanı", "Sag");
            left.Changed += delegate(FanTarget t) { OnFanChanged(t, true); };
            right.Changed += delegate(FanTarget t) { OnFanChanged(t, false); };
            Find<Border>("SolRotor").Child = leftRotor;
            Find<Border>("SagRotor").Child = rightRotor;

            saveTimer = OneShot(0.6, settings.Save);
            flashTimer = OneShot(8, delegate { flash = null; RefreshStatus(); });
            testTimer = OneShot(45, delegate { EndTest("Test yanıtsız kaldı, fanlar önceki ayarına döndü."); });
            animation = new DispatcherTimer(DispatcherPriority.Render) { Interval = TimeSpan.FromMilliseconds(40) };
            animation.Tick += delegate { Animate(); };

            BuildPresets();
            BuildLimits();

            var linked = Find<CheckBox>("Birlikte");
            linked.IsChecked = settings.Linked;
            OnToggle(linked, delegate(bool on) { settings.Linked = on; saveTimer.Start(); });

            OnClick("HepsiOtomatik", delegate { SetBoth(false, 0); });
            OnClick("TarafTesti", StartTest);
            OnClick("TestEt", StartTest);
            OnClick("TestSonra", delegate { testPostponed = true; RefreshStatus(); });
            OnClick("TestSol", delegate { AnswerTest(1); });
            OnClick("TestSag", delegate { AnswerTest(2); });
            OnClick("TestVazgec", delegate { EndTest(null); });
            OnClick("Kur", Install);
            OnClick("KurEvet", Install);
            OnClick("KurHayir", delegate { settings.InstallOffered = true; saveTimer.Start(); RefreshStatus(); });
            OnClick("Cikis", Quit);

            bool installed = Installer.IsInstalledCopy;
            Find<Button>("Kur").Visibility = installed ? Visibility.Collapsed : Visibility.Visible;
            var autoStart = Find<CheckBox>("Baslangic");
            autoStart.Visibility = installed ? Visibility.Visible : Visibility.Collapsed;
            autoStart.IsChecked = installed && Installer.AutoStart;
            OnToggle(autoStart, delegate(bool on)
            {
                if (on == Installer.AutoStart) return;      // başarısız olunca geri çevrilen anahtar da buraya gelir
                if (!Try(delegate { Installer.AutoStart = on; }, "Ayar değiştirilemedi")) autoStart.IsChecked = !on;
            });

            window.SourceInitialized += delegate { Theme.ApplyTitleBar(window); };
            window.IsVisibleChanged += delegate { RefreshActivity(); };
            window.StateChanged += delegate { RefreshActivity(); };
            window.Closing += OnClosing;

            controller.SetCpuLimit(settings.CpuLimit);
            controller.Updated += delegate(FanSnapshot s)
            {
                window.Dispatcher.BeginInvoke(new Action(delegate { OnSnapshot(s); }));
            };
            ApplySettings();
            RefreshReadings();
        }

        // ---- Pencere ----

        public void Open()
        {
            window.Show();
            if (window.WindowState == WindowState.Minimized) window.WindowState = WindowState.Normal;
            window.Activate();
        }

        public void Quit()
        {
            if (saveTimer.IsEnabled) { saveTimer.Stop(); settings.Save(); }
            quitting = true;
            Application.Current.Shutdown();     // fanları otomatiğe Program.cs bırakır
        }

        public void RefreshTheme()
        {
            Theme.Apply(Application.Current.Resources);
            Theme.ApplyTitleBar(window);
            leftRotor.InvalidateVisual();
            rightRotor.InvalidateVisual();
            RefreshReadings();
        }

        /// <summary>Durum satırında kısa süre görünen bir ileti gösterir.</summary>
        public void Flash(string text)
        {
            flash = text;
            flashTimer.Stop();
            flashTimer.Start();
            RefreshStatus();
        }

        void OnClosing(object sender, CancelEventArgs e)
        {
            if (quitting) return;
            e.Cancel = true;
            if (testing) EndTest(null);
            window.Hide();
            if (settings.TrayHintShown) return;
            settings.TrayHintShown = true;
            saveTimer.Start();
            if (FirstHidden != null) FirstHidden();
        }

        void RefreshActivity()
        {
            bool active = window.IsVisible && window.WindowState != WindowState.Minimized;
            controller.SetForeground(active);
            animation.IsEnabled = active && SystemParameters.ClientAreaAnimation;   // Windows'ta animasyon kapalıysa dönmesin
        }

        void Animate()
        {
            double now = clock.Elapsed.TotalSeconds, passed = Math.Min(0.1, now - lastFrame);
            lastFrame = now;
            leftRotor.Advance(passed);
            rightRotor.Advance(passed);
        }

        // ---- Fan ayarları ----

        /// <summary>İki fanı birden ayarlar. Otomatiğe alırken elle verilmiş son yüzdeler unutulmaz.</summary>
        public void SetBoth(bool manual, int percent)
        {
            settings.Left = new FanTarget(manual, manual ? percent : settings.Left.Percent);
            settings.Right = new FanTarget(manual, manual ? percent : settings.Right.Percent);
            ApplySettings();
            saveTimer.Start();
        }

        public bool IsBoth(bool manual, int percent)
        {
            FanTarget l = settings.Left, r = settings.Right;
            return l.Manual == manual && r.Manual == manual && (!manual || l.Percent == percent && r.Percent == percent);
        }

        void OnFanChanged(FanTarget target, bool isLeft)
        {
            if (isLeft || settings.Linked) settings.Left = target;
            if (!isLeft || settings.Linked) settings.Right = target;
            ApplySettings();
            saveTimer.Stop();       // sürüklerken her adımda değil, durunca yaz
            saveTimer.Start();
        }

        /// <summary>Ayarları denetleyiciye gönderir ve ekrana yansıtır.</summary>
        void ApplySettings()
        {
            if (settings.LeftFan == 1) controller.SetTargets(settings.Left, settings.Right);
            else controller.SetTargets(settings.Right, settings.Left);

            left.SetTarget(settings.Left);
            right.SetTarget(settings.Right);
            for (int i = 0; i < presetButtons.Count; i++)
                presetButtons[i].Tag = IsBoth(true, Preset.All[i].Percent) ? "secili" : null;
            Find<Button>("HepsiOtomatik").Tag = IsBoth(false, 0) ? "secili" : null;
            RefreshStatus();
            if (Changed != null) Changed();
        }

        void BuildPresets()
        {
            foreach (Preset p in Preset.All)
            {
                int percent = p.Percent;
                var amount = new TextBlock { Text = " %" + percent };
                amount.SetResourceReference(TextBlock.ForegroundProperty, "Soluk");
                var content = new StackPanel { Orientation = Orientation.Horizontal };
                content.Children.Add(new TextBlock { Text = p.Name });
                content.Children.Add(amount);

                var button = new Button { Content = content, Padding = new Thickness(4, 0, 4, 0), Margin = new Thickness(3) };
                AutomationProperties.SetName(button, p.Name + ", iki fan %" + percent);
                button.Click += delegate { SetBoth(true, percent); };
                presetButtons.Add(button);
                Find<Panel>("Hazirlar").Children.Add(button);
            }
        }

        void BuildLimits()
        {
            foreach (int value in cpuLimits)
            {
                int limit = value;
                var option = new RadioButton { Content = limit + "°", IsChecked = settings.CpuLimit == limit };
                AutomationProperties.SetName(option, "Isı koruması " + limit + " derece");
                option.Checked += delegate
                {
                    settings.CpuLimit = limit;
                    controller.SetCpuLimit(limit);
                    saveTimer.Start();
                };
                Find<Panel>("Koruma").Children.Add(option);
            }
        }

        // ---- Ekran ----

        void OnSnapshot(FanSnapshot snapshot)
        {
            last = snapshot;
            if (testing && (!snapshot.Connected || snapshot.Protecting)) EndTest(null);
            RefreshReadings();
            RefreshStatus();
            if (Changed != null) Changed();
        }

        void RefreshReadings()
        {
            FanStatus s = last.Status;
            bool straight = settings.LeftFan == 1;
            bool known = last.Connected && !testing;    // test sırasında ekran yanıtı ele vermesin
            ShowFan(left, leftRotor, settings.Left, known, straight ? s.Duty1 : s.Duty2, straight ? s.Rpm1 : s.Rpm2);
            ShowFan(right, rightRotor, settings.Right, known, straight ? s.Duty2 : s.Duty1, straight ? s.Rpm2 : s.Rpm1);
            left.Role = straight ? "işlemci" : "ekran kartı";
            right.Role = straight ? "ekran kartı" : "işlemci";

            ShowChip(straight ? "Sol" : "Sag", "İşlemci", s.CpuTemp, settings.CpuLimit);
            ShowChip(straight ? "Sag" : "Sol", "Ekran kartı", s.GpuTemp, settings.CpuLimit - FanController.GpuLimitOffset);

            var heat = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
            heat.GradientStops.Add(new GradientStop(Theme.Get("Bakir"), 0));
            heat.GradientStops.Add(new GradientStop(HeatColor(straight ? s.CpuTemp : s.GpuTemp), 0.35));
            heat.GradientStops.Add(new GradientStop(HeatColor(straight ? s.GpuTemp : s.CpuTemp), 0.65));
            heat.GradientStops.Add(new GradientStop(Theme.Get("Bakir"), 1));
            heat.Freeze();
            Find<Shape>("Boru1").Fill = heat;
            Find<Shape>("Boru2").Fill = heat;
        }

        void ShowFan(FanPanel panel, Rotor rotor, FanTarget target, bool known, int duty, int rpm)
        {
            panel.Show(known, duty, rpm, last.Protecting);
            rotor.Rpm = known ? rpm : 0;
            rotor.SetColor(!known || !target.Manual ? "Pervane" : last.Protecting ? "Sicak" : "Vurgu");
        }

        void ShowChip(string side, string name, int celsius, int limit)
        {
            Find<TextBlock>(side + "CipAd").Text = name;
            var value = Find<TextBlock>(side + "CipIsi");
            value.Text = last.Connected && celsius > 0 ? celsius + "°C" : "–";
            value.SetResourceReference(TextBlock.ForegroundProperty, celsius >= limit ? "Sicak" : "Murekkep");
        }

        /// <summary>Isı borularının rengi: 55°'ye kadar bakır, 90°'de kızgın.</summary>
        static Color HeatColor(int celsius)
        {
            float t = Math.Max(0, Math.Min(1, (celsius - 55) / 35f));
            return Theme.Get("Bakir") * (1 - t) + Theme.Get("Sicak") * t;
        }

        /// <summary>Durum satırı: o an en önemli olan tek şeyi söyler, gerekiyorsa yanında düğme gösterir.</summary>
        void RefreshStatus()
        {
            string light = "Pervane", text, actions = null;
            if (last.Error != null)
            {
                light = "Sicak";
                text = "Fanlara ulaşılamıyor, yeniden deneniyor. " + last.Error;
            }
            else if (testing)
            {
                light = "Vurgu";
                text = "Tek fan hızlandı. Ekrana bakarken ses hangi taraftan geliyor?";
                actions = "TestSorusu";
            }
            else if (last.Protecting)
            {
                light = "Sicak";
                text = "Bilgisayar çok ısındı: soğuyana kadar elle ayarlı fanlar %100 dönüyor.";
            }
            else if (flash != null)
            {
                light = "Vurgu";
                text = flash;
            }
            else if (!settings.SideVerified && !testPostponed)
            {
                text = "Hangi fan sağda, hangisi solda? Kısa bir testle doğru eşleştir.";
                actions = "TestOnerisi";
            }
            else if (!settings.InstallOffered && !Installer.IsInstalledCopy)
            {
                text = "Bilgisayara kurulsun mu? Windows açılınca kendisi başlar, son ayarını uygular.";
                actions = "KurulumOnerisi";
            }
            else
            {
                if (settings.Left.Manual || settings.Right.Manual) light = "Vurgu";
                text = Describe(settings.Left, settings.Right);
            }

            Find<TextBlock>("Durum").Text = text;
            Find<Shape>("DurumIsigi").SetResourceReference(Shape.FillProperty, light);
            foreach (string name in new[] { "TestOnerisi", "TestSorusu", "KurulumOnerisi" })
                Find<UIElement>(name).Visibility = name == actions ? Visibility.Visible : Visibility.Collapsed;
            Find<UIElement>("Denetimler").IsEnabled = last.Error == null && !testing;
            Find<UIElement>("TarafTesti").IsEnabled = last.Connected && !testing && !last.Protecting;
        }

        static string Describe(FanTarget l, FanTarget r)
        {
            if (!l.Manual && !r.Manual) return "Otomatik: iki fanı da bilgisayar ayarlıyor.";
            if (!r.Manual) return "Sol fan elle %" + l.Percent + ", sağ fan otomatik.";
            if (!l.Manual) return "Sağ fan elle %" + r.Percent + ", sol fan otomatik.";
            if (l.Percent == r.Percent) return "Elle ayarlı: iki fan da %" + l.Percent + ".";
            return "Elle ayarlı: sol fan %" + l.Percent + ", sağ fan %" + r.Percent + ".";
        }

        // ---- Sağ/sol testi ----

        void StartTest()
        {
            testing = true;
            controller.SetTest(1);
            testTimer.Start();
            RefreshReadings();
            RefreshStatus();
        }

        /// <param name="leftFan">Solda duran fanın numarası; ses soldan geldiyse testte dönen 1. fandır.</param>
        void AnswerTest(int leftFan)
        {
            settings.LeftFan = leftFan;
            settings.SideVerified = true;
            saveTimer.Start();
            EndTest(leftFan == 1
                ? "Tamam: solda işlemci fanı, sağda ekran kartı fanı var."
                : "Tamam: solda ekran kartı fanı, sağda işlemci fanı var.");
            ApplySettings();
        }

        void EndTest(string message)
        {
            testing = false;
            testTimer.Stop();
            controller.SetTest(0);
            RefreshReadings();
            if (message != null) Flash(message); else RefreshStatus();
        }

        // ---- Kurulum ----

        void Install()
        {
            if (!Try(delegate { Installer.Install(true, true); }, "Kurulum yapılamadı")) return;
            settings.InstallOffered = true;
            saveTimer.Stop();
            settings.Save();
            // Kurulu kopya bunun kapanmasını bekleyip yerini alır.
            Process.Start(Installer.InstalledExe, Program.InstalledArgument + " " + Process.GetCurrentProcess().Id);
            Quit();
        }

        public void Uninstall()
        {
            if (!ConfirmUninstall()) return;
            saveTimer.Stop();
            if (Try(Installer.Uninstall, "Kaldırma tamamlanamadı")) Quit();
        }

        public static bool ConfirmUninstall()
        {
            return MessageBox.Show(
                "Fan Kontrol bu bilgisayardan kaldırılsın mı?\n\nFanlar otomatiğe döner, kısayollar ve ayarların silinir.",
                "Fan Kontrol", MessageBoxButton.YesNo, MessageBoxImage.Question, MessageBoxResult.No) == MessageBoxResult.Yes;
        }

        public static bool Try(Action action, string failure)
        {
            try { action(); return true; }
            catch (Exception ex)
            {
                if (!(ex is IOException || ex is UnauthorizedAccessException || ex is SecurityException || ex is COMException)) throw;
                MessageBox.Show(failure + ".\n\n" + ex.Message, "Fan Kontrol", MessageBoxButton.OK, MessageBoxImage.Warning);
                return false;
            }
        }

        // ---- Yardımcılar ----

        T Find<T>(string name) where T : class { return (T)window.FindName(name); }

        void OnClick(string name, Action action) { Find<Button>(name).Click += delegate { action(); }; }

        /// <summary>Click yerine Checked/Unchecked: ekran okuyucu ve sesle kullanım Click üretmez.</summary>
        static void OnToggle(CheckBox box, Action<bool> action)
        {
            box.Checked += delegate { action(true); };
            box.Unchecked += delegate { action(false); };
        }

        static DispatcherTimer OneShot(double seconds, Action action)
        {
            var timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(seconds) };
            timer.Tick += delegate { timer.Stop(); action(); };
            return timer;
        }
    }
}
