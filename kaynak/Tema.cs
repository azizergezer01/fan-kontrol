using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using Microsoft.Win32;

namespace FanKontrol
{
    /// <summary>Exe'nin içine gömülü .xaml dosyalarını yükler.</summary>
    static class Xaml
    {
        public static T Load<T>(string name)
        {
            using (Stream s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
                return (T)XamlReader.Load(s);
        }
    }

    /// <summary>Renkler. Windows'un açık/koyu uygulama temasını izler.</summary>
    static class Theme
    {
        // ad, açık, koyu
        static readonly string[,] colors =
        {
            { "Zemin",     "#F4F6F8", "#161B20" },
            { "Govde",     "#E6EBEF", "#1E252C" },  // şema bandı ve seçenek yuvaları
            { "Yuzey",     "#FFFFFF", "#28313A" },
            { "Kuyu",      "#D9E0E6", "#12171B" },  // fanın hava girişi
            { "Murekkep",  "#17212B", "#E9EEF2" },
            { "Soluk",     "#566470", "#9BA9B5" },
            { "Cizgi",     "#CFD7DE", "#37434E" },
            { "Ray",       "#D0D8DF", "#3B4752" },
            { "Pervane",   "#8493A0", "#6E7D8A" },
            { "Vurgu",     "#0B6E69", "#3DBDB3" },  // elle ayarlı olan her şey
            { "VurguAcik", "#E3F0EF", "#1C3635" },
            { "VurguYazi", "#FFFFFF", "#06201E" },
            { "Bakir",     "#B9784A", "#B97F53" },  // ısı boruları
            { "Sicak",     "#C2360C", "#FF7A4D" },
        };

        public static bool Dark { get; private set; }

        public static void Apply(ResourceDictionary resources)
        {
            object light = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
            Dark = light is int && (int)light == 0;
            for (int i = 0; i < colors.GetLength(0); i++)
            {
                var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(colors[i, Dark ? 2 : 1]));
                brush.Freeze();
                resources[colors[i, 0]] = brush;
            }
        }

        public static Color Get(string name)
        {
            return ((SolidColorBrush)Application.Current.Resources[name]).Color;
        }

        /// <summary>Başlık çubuğunu pencere zeminiyle aynı renge boyar (Windows 11; eskilerde etkisizdir).</summary>
        public static void ApplyTitleBar(Window window)
        {
            IntPtr handle = new WindowInteropHelper(window).Handle;
            if (handle == IntPtr.Zero) return;
            Color c = Get("Zemin");
            int dark = Dark ? 1 : 0, caption = c.R | c.G << 8 | c.B << 16;
            DwmSetWindowAttribute(handle, 20, ref dark, 4);
            DwmSetWindowAttribute(handle, 35, ref caption, 4);
        }

        [DllImport("dwmapi.dll")]
        static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    }
}
