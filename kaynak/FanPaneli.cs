using System;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;

namespace FanKontrol
{
    /// <summary>Tek fanın ayar paneli (Fan.xaml). Elle ayarda istenen, otomatikte gerçekleşen yüzdeyi gösterir.</summary>
    sealed class FanPanel
    {
        static readonly CultureInfo turkish = CultureInfo.GetCultureInfo("tr-TR");

        readonly RadioButton auto, manual;
        readonly TextBlock role, rpmText, rpmUnit;
        readonly TextBox number;
        readonly FrameworkElement underline;
        readonly Slider slider;

        FanTarget target;
        int actual;             // fanın o anki gücü, yüzde
        bool protecting;
        bool updating;          // değişikliği kullanıcı değil program yapıyor
        string typedFrom;       // sayı kutusuna girildiğinde yazan değer
        readonly DispatcherTimer typing = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
        int wheel;

        /// <summary>Kullanıcı bu fanın ayarını değiştirdi.</summary>
        public event Action<FanTarget> Changed;

        public FanPanel(Border host, string name, string accusative, string idPrefix)
        {
            var root = Xaml.Load<FrameworkElement>("Fan.xaml");
            host.Child = root;
            Func<string, object> find = root.FindName;

            auto = (RadioButton)find("Otomatik");
            manual = (RadioButton)find("Elle");
            role = (TextBlock)find("Gorev");
            rpmText = (TextBlock)find("Devir");
            rpmUnit = (TextBlock)find("DevirBirim");
            number = (TextBox)find("Sayi");
            underline = (FrameworkElement)find("SayiCizgi");
            slider = (Slider)find("Hiz");
            var numberArea = (FrameworkElement)find("SayiAlani");
            var minus = (RepeatButton)find("Eksi");
            var plus = (RepeatButton)find("Arti");
            ((TextBlock)find("Ad")).Text = name;

            // Ekran okuyucu ve otomasyon için adlar (iki panelin parçaları aynı adı taşımasın).
            Identify(auto, idPrefix + "Otomatik", name + ": otomatik");
            Identify(manual, idPrefix + "Elle", name + ": elle");
            Identify(number, idPrefix + "Sayi", name + " yüzdesi");
            Identify(slider, idPrefix + "Hiz", name + " hızı, yüzde");
            Identify(minus, idPrefix + "Eksi", accusative + " yavaşlat");
            Identify(plus, idPrefix + "Arti", accusative + " hızlandır");
            Identify(rpmText, idPrefix + "Devir", null);

            auto.Checked += delegate { if (!updating) Change(new FanTarget(false, target.Percent)); };
            manual.Checked += delegate { if (!updating) Change(new FanTarget(true, target.Percent)); };
            minus.Click += delegate { Nudge(-1); };
            plus.Click += delegate { Nudge(1); };

            slider.ValueChanged += delegate { if (!updating) Change(new FanTarget(true, (int)Math.Round(slider.Value))); };
            slider.PreviewMouseLeftButtonDown += OnTrackPressed;
            slider.PreviewMouseWheel += OnWheel;

            numberArea.PreviewMouseWheel += OnWheel;
            numberArea.MouseLeftButtonDown += delegate { number.Focus(); };
            number.PreviewMouseLeftButtonDown += delegate(object sender, MouseButtonEventArgs e)
            {
                if (number.IsKeyboardFocused) return;
                number.Focus();     // ilk tıklama sayının tamamını seçsin, hemen üzerine yazılabilsin
                e.Handled = true;
            };
            number.GotKeyboardFocus += delegate
            {
                typedFrom = number.Text;
                underline.Visibility = Visibility.Visible;
                number.SelectAll();
            };
            number.LostKeyboardFocus += delegate
            {
                underline.Visibility = Visibility.Hidden;
                if (number.Text != typedFrom) Commit(); else Refresh(false);
            };
            // Yazmayı bırakınca Enter beklemeden uygula; kutuya dokunma ki yazmaya devam edilebilsin.
            number.TextChanged += delegate
            {
                typing.Stop();
                if (!updating && number.IsKeyboardFocused) typing.Start();
            };
            typing.Tick += delegate
            {
                typing.Stop();
                int percent;
                if (number.IsKeyboardFocused && int.TryParse(number.Text, out percent)) Change(new FanTarget(true, percent), false);
            };
            number.PreviewKeyDown += OnNumberKey;
            number.PreviewTextInput += delegate(object sender, TextCompositionEventArgs e) { e.Handled = !IsDigits(e.Text); };
            DataObject.AddPastingHandler(number, delegate(object sender, DataObjectPastingEventArgs e)
            {
                if (!IsDigits(e.DataObject.GetData(DataFormats.UnicodeText) as string)) e.CancelCommand();
            });
        }

        /// <summary>Fanın neyi soğuttuğu: "işlemci" ya da "ekran kartı".</summary>
        public string Role { set { role.Text = value; } }

        public void SetTarget(FanTarget value)
        {
            target = value;
            Refresh(false);
        }

        /// <summary>Okunan son değerler. known=false: gösterilecek değer yok (bağlantı kesik ya da test sürüyor).</summary>
        public void Show(bool known, int duty, int rpm, bool protect)
        {
            if (known) actual = FanController.ToPercent(duty);
            protecting = known && protect;
            rpmText.Text = !known ? "–" : rpm == 0 ? "Duruyor" : rpm.ToString("N0", turkish);
            rpmUnit.Visibility = known && rpm > 0 ? Visibility.Visible : Visibility.Collapsed;
            Refresh(false);
        }

        void Change(FanTarget value, bool overwrite = true)
        {
            target = value;
            Refresh(overwrite);
            if (Changed != null) Changed(value);
        }

        int Shown { get { return target.Manual ? target.Percent : actual; } }

        void Nudge(int delta) { Change(new FanTarget(true, Shown + delta)); }

        /// <param name="overwrite">Kullanıcı sayı kutusuna yazıyor olsa bile kutuyu güncelle.</param>
        void Refresh(bool overwrite)
        {
            updating = true;
            auto.IsChecked = !target.Manual;
            manual.IsChecked = target.Manual;
            slider.Value = Shown;
            if (overwrite || !number.IsKeyboardFocused)
            {
                typing.Stop();
                number.Text = Shown.ToString();
                if (number.IsKeyboardFocused) { typedFrom = number.Text; number.SelectAll(); }
            }
            updating = false;

            slider.SetResourceReference(Control.ForegroundProperty, !target.Manual ? "Soluk" : protecting ? "Sicak" : "Vurgu");
            number.SetResourceReference(Control.ForegroundProperty, target.Manual ? "Murekkep" : "Soluk");
        }

        void Commit()
        {
            int percent;
            if (int.TryParse(number.Text, out percent)) Change(new FanTarget(true, percent));
            else Refresh(true);
        }

        void OnNumberKey(object sender, KeyEventArgs e)
        {
            switch (e.Key)
            {
                case Key.Enter: Commit(); break;
                case Key.Escape: Refresh(true); break;
                case Key.Up: Nudge(1); break;
                case Key.Down: Nudge(-1); break;
                case Key.Space: break;      // boşluk PreviewTextInput'a uğramaz, burada engellenir
                default: return;
            }
            e.Handled = true;
        }

        void OnWheel(object sender, MouseWheelEventArgs e)
        {
            wheel += e.Delta;               // dokunmatik yüzey küçük adımlar gönderir, 120 olunca bir adım say
            int steps = wheel / Mouse.MouseWheelDeltaForOneLine;
            wheel -= steps * Mouse.MouseWheelDeltaForOneLine;
            if (steps != 0) Nudge(steps);
            e.Handled = true;
        }

        /// <summary>Rayın herhangi bir yerine basınca topuz oraya gelsin ve bırakmadan sürüklenebilsin.</summary>
        void OnTrackPressed(object sender, MouseButtonEventArgs e)
        {
            var track = (Track)slider.Template.FindName("PART_Track", slider);
            if (track.Thumb.IsMouseOver) return;
            slider.Value = Math.Round(track.ValueFromPoint(e.GetPosition(track)));
            slider.UpdateLayout();
            track.Thumb.RaiseEvent(new MouseButtonEventArgs(e.MouseDevice, e.Timestamp, MouseButton.Left)
            {
                RoutedEvent = UIElement.MouseLeftButtonDownEvent
            });
            e.Handled = true;
        }

        static bool IsDigits(string text)
        {
            if (string.IsNullOrEmpty(text)) return false;
            foreach (char c in text) if (c < '0' || c > '9') return false;
            return true;
        }

        static void Identify(UIElement element, string id, string name)
        {
            AutomationProperties.SetAutomationId(element, id);
            if (name != null) AutomationProperties.SetName(element, name);
        }
    }
}
