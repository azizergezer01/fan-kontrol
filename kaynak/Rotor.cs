using System;
using System.Windows;
using System.Windows.Media;

namespace FanKontrol
{
    /// <summary>Şemadaki fan: gövdesi sabit, pervanesi gerçek devirle orantılı döner, fan durunca durur.</summary>
    public sealed class Rotor : FrameworkElement
    {
        const double Size = 168, C = Size / 2;
        const int Blades = 9;

        readonly DrawingVisual housing = new DrawingVisual(), wheel = new DrawingVisual();
        readonly RotateTransform angle = new RotateTransform(0, C, C);
        double speed;               // derece/sn
        string colorKey = "Pervane";

        public int Rpm;

        public Rotor()
        {
            Width = Height = Size;
            wheel.Transform = angle;
            AddVisualChild(housing);
            AddVisualChild(wheel);
        }

        protected override int VisualChildrenCount { get { return 2; } }
        protected override Visual GetVisualChild(int index) { return index == 0 ? housing : wheel; }

        public void SetColor(string key)
        {
            if (key == colorKey) return;
            colorKey = key;
            InvalidateVisual();
        }

        /// <summary>Pervaneyi geçen süre kadar ilerletir. Hız gözle izlenebilsin diye gerçeğinden çok yavaştır.</summary>
        public void Advance(double seconds)
        {
            double target = Rpm <= 0 ? 0 : 50 + Rpm / 5400.0 * 260;
            speed += (target - speed) * Math.Min(1, seconds * 3);
            if (speed < 1 && target == 0) { speed = 0; return; }
            angle.Angle = (angle.Angle + speed * seconds) % 360;
        }

        protected override void OnDpiChanged(DpiScale oldDpi, DpiScale newDpi) { InvalidateVisual(); }

        protected override void OnRender(DrawingContext unused)
        {
            // İki parça da hazır resim olarak saklanır; dönerken her karede yeniden çizilmeleri işlemciyi yorardı.
            double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
            housing.CacheMode = new BitmapCache(scale);
            wheel.CacheMode = new BitmapCache(scale * 1.5);
            DrawHousing();
            DrawWheel();
        }

        void DrawHousing()
        {
            var line = new Pen(Find("Cizgi"), 1);
            using (DrawingContext dc = housing.RenderOpen())
            {
                dc.DrawRoundedRectangle(Find("Yuzey"), line, new Rect(0.5, 0.5, Size - 1, Size - 1), 30, 30);
                foreach (double x in new[] { 17.0, Size - 17 })
                    foreach (double y in new[] { 17.0, Size - 17 })
                        dc.DrawEllipse(Find("Govde"), line, new Point(x, y), 4, 4);
                dc.DrawEllipse(Find("Kuyu"), line, new Point(C, C), 71, 71);
            }
        }

        void DrawWheel()
        {
            Brush color = Find(colorKey);
            using (DrawingContext dc = wheel.RenderOpen())
            {
                var blades = new StreamGeometry();
                using (StreamGeometryContext g = blades.Open())
                    for (int i = 0; i < Blades; i++)
                    {
                        double a = i * 360.0 / Blades;
                        g.BeginFigure(At(22, a), true, true);
                        g.QuadraticBezierTo(At(50, a - 3), At(65, a - 33), true, true);
                        g.ArcTo(At(65, a - 17), new Size(65, 65), 0, false, SweepDirection.Clockwise, true, true);
                        g.QuadraticBezierTo(At(49, a + 19), At(22, a + 27), true, true);
                    }
                blades.Freeze();
                dc.DrawGeometry(color, null, blades);
                dc.DrawEllipse(color, new Pen(Find("Kuyu"), 3), new Point(C, C), 26, 26);
                dc.DrawEllipse(Find("Yuzey"), null, new Point(C, C), 6, 6);
            }
        }

        static Point At(double radius, double degrees)
        {
            double r = degrees * Math.PI / 180;
            return new Point(C + radius * Math.Cos(r), C + radius * Math.Sin(r));
        }

        Brush Find(string key) { return (Brush)FindResource(key); }
    }
}
