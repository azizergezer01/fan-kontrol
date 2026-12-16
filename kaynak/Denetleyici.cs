using System;
using System.Threading;

namespace FanKontrol
{
    /// <summary>Bir fan için istenen durum: otomatik ya da elle verilen yüzde.</summary>
    public struct FanTarget
    {
        public readonly bool Manual;
        public readonly int Percent;    // otomatikteyken de son elle verilen değeri saklar

        public FanTarget(bool manual, int percent)
        {
            Manual = manual;
            Percent = Math.Max(0, Math.Min(100, percent));
        }
    }

    /// <summary>Denetleyicinin arayüze gönderdiği son durum.</summary>
    public sealed class FanSnapshot
    {
        public bool Connected;
        public string Error;
        public FanStatus Status;
        public bool Protecting;     // ısı koruması devrede
    }

    /// <summary>
    /// Fanları istenen yüzdede tutar. Arka planda döngüyle çalışır; her turda durumu okur ve
    /// yalnızca gerekince yazar. Başka bir program (Control Center, Fn tuşu) hızı değiştirirse geri alır.
    /// </summary>
    public sealed class FanController : IDisposable
    {
        /// <summary>Ekran kartı işlemciden daha düşük sıcaklıkta kısıtlandığı için sınırı da o kadar düşüktür.</summary>
        public const int GpuLimitOffset = 7;

        const double HotSeconds = 3;    // anlık sıçramalarda devreye girmemek için
        const double CoolSeconds = 8;
        const int CoolMargin = 10;      // sınırın bu kadar altına inince koruma biter
        const int FailureLimit = 3;

        enum Owner { Unknown, System, Us }

        readonly IFanHardware hardware;
        readonly Func<double> clock;
        readonly AutoResetEvent wake = new AutoResetEvent(false);
        readonly object gate = new object();        // istenen ayarlar
        readonly object hardwareGate = new object(); // Step ile Suspend/Dispose üst üste binmesin
        Thread thread;
        volatile bool stopping;

        FanTarget target1, target2;
        int cpuLimit = 95;
        int testFan;
        bool foreground;

        // hardwareGate altında kullanılanlar
        bool suspended;
        Owner owner1, owner2;
        bool protecting;
        double? since;
        int failures;
        bool wrote;             // son turda yazıldı; sonucu ekrana çabuk yansısın diye bir sonraki tur erken yapılır
        FanSnapshot last = new FanSnapshot();

        /// <summary>Her turdan sonra arka plan iş parçacığında çağrılır.</summary>
        public event Action<FanSnapshot> Updated;

        public FanController(IFanHardware hardware, Func<double> clock)
        {
            this.hardware = hardware;
            this.clock = clock;
        }

        public void Start()
        {
            thread = new Thread(Run) { IsBackground = true, Name = "Fan denetleyici" };
            thread.Start();
        }

        public void SetTargets(FanTarget fan1, FanTarget fan2)
        {
            lock (gate) { target1 = fan1; target2 = fan2; }
            wake.Set();
        }

        public void SetCpuLimit(int celsius)
        {
            lock (gate) cpuLimit = celsius;
            wake.Set();
        }

        /// <summary>Pencere açıkken daha sık okunur.</summary>
        public void SetForeground(bool value)
        {
            lock (gate) foreground = value;
            wake.Set();
        }

        /// <summary>Sağ/sol testi: yalnızca verilen fan döner (1 ya da 2). 0 testi bitirir.</summary>
        public void SetTest(int fan)
        {
            lock (gate) testFan = fan;
            wake.Set();
        }

        /// <summary>Bilgisayar uykuya geçerken fanları sisteme bırakır.</summary>
        public void Suspend()
        {
            lock (hardwareGate) { suspended = true; Release(); }
        }

        public void Resume()
        {
            lock (hardwareGate) { suspended = false; owner1 = owner2 = Owner.Unknown; protecting = false; since = null; }
            wake.Set();
        }

        public void Dispose()
        {
            stopping = true;
            wake.Set();
            if (thread != null) thread.Join(3000);
            lock (hardwareGate) { suspended = true; Release(); }
        }

        void Run()
        {
            while (!stopping)
            {
                FanSnapshot snapshot = Step();
                Action<FanSnapshot> handler = Updated;
                if (handler != null && !stopping) handler(snapshot);
                Thread.Sleep(50);   // sürükleme sırasında EC'yi boğmamak için en çok ~15 tur/sn
                wake.WaitOne(Interval());
            }
        }

        int Interval()
        {
            lock (gate)
            {
                if (wrote) return 400;
                if (foreground || protecting || since != null || testFan != 0) return 1000;
                return target1.Manual || target2.Manual ? 2000 : 5000;
            }
        }

        /// <summary>Tek tur: oku, korumayı değerlendir, gerekiyorsa yaz.</summary>
        public FanSnapshot Step()
        {
            FanTarget t1, t2; int limit, test;
            lock (gate) { t1 = target1; t2 = target2; limit = cpuLimit; test = testFan; }

            lock (hardwareGate)
            {
                wrote = false;
                if (suspended) return last;
                try
                {
                    FanStatus status = hardware.Read();
                    UpdateProtection(status, limit);
                    Apply(status, t1, t2, test);
                    failures = 0;
                    last = new FanSnapshot { Connected = true, Status = status, Protecting = protecting };
                }
                catch (FanHardwareException ex)
                {
                    // Tek seferlik hatayı yok say; sürerse sıcaklığı göremiyoruz demektir, fanları sisteme bırak.
                    if (++failures >= FailureLimit)
                    {
                        if (failures == FailureLimit) Release();
                        last = new FanSnapshot { Connected = false, Error = ex.Message };
                    }
                }
                return last;
            }
        }

        void UpdateProtection(FanStatus s, int cpuMax)
        {
            int gpuMax = cpuMax - GpuLimitOffset;
            bool leaving = protecting
                ? s.CpuTemp <= cpuMax - CoolMargin && s.GpuTemp <= gpuMax - CoolMargin
                : s.CpuTemp >= cpuMax || s.GpuTemp >= gpuMax;
            if (!leaving) { since = null; return; }

            double now = clock();
            if (since == null) since = now;
            if (now - since.Value < (protecting ? CoolSeconds : HotSeconds)) return;
            protecting = !protecting;
            since = null;
        }

        void Apply(FanStatus s, FanTarget t1, FanTarget t2, int test)
        {
            bool manual1 = t1.Manual || test != 0, manual2 = t2.Manual || test != 0;
            int duty1 = ToDuty(t1.Percent), duty2 = ToDuty(t2.Percent);
            if (test != 0) { duty1 = test == 1 ? 255 : 0; duty2 = test == 2 ? 255 : 0; }
            if (protecting) duty1 = duty2 = 255;

            bool write = manual1 && (owner1 != Owner.Us || Math.Abs(s.Duty1 - duty1) > 1)
                      || manual2 && (owner2 != Owner.Us || Math.Abs(s.Duty2 - duty2) > 1);
            if (write)
            {
                // Komut iki fanı birden yazar. Otomatik kalacak fana o anki gücünü verip hemen aşağıda geri bırakıyoruz.
                owner1 = owner2 = Owner.Unknown;
                wrote = true;
                hardware.SetManual(manual1 ? duty1 : s.Duty1, manual2 ? duty2 : s.Duty2);
                if (manual1) owner1 = Owner.Us;
                if (manual2) owner2 = Owner.Us;
            }

            bool release1 = !manual1 && owner1 != Owner.System, release2 = !manual2 && owner2 != Owner.System;
            if (release1 || release2)
            {
                wrote = true;
                hardware.SetAuto(release1, release2);
                if (release1) owner1 = Owner.System;
                if (release2) owner2 = Owner.System;
            }
        }

        void Release()
        {
            owner1 = owner2 = Owner.Unknown;
            try { hardware.SetAuto(true, true); }
            catch (FanHardwareException) { }    // sürücüye ulaşılamıyorsa yapılacak bir şey yok
        }

        public static int ToDuty(int percent) { return (int)Math.Round(percent * 255 / 100.0); }
        public static int ToPercent(int duty) { return (int)Math.Round(duty * 100 / 255.0); }
    }
}
