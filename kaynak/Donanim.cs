using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.Win32.SafeHandles;

namespace FanKontrol
{
    /// <summary>Fanlardan ve sensörlerden okunan anlık değerler.</summary>
    public struct FanStatus
    {
        public int Duty1, Duty2;        // 0-255 (EC'nin fana verdiği güç)
        public int Rpm1, Rpm2;
        public int CpuTemp, GpuTemp;    // °C
    }

    /// <summary>Denetleyicinin donanımdan beklediği her şey. Testlerde sahtesiyle değiştirilebilir.</summary>
    public interface IFanHardware
    {
        FanStatus Read();
        /// <summary>İki fanı da elle verilen güce (0-255) alır.</summary>
        void SetManual(int duty1, int duty2);
        /// <summary>Seçilen fanları bilgisayarın kendi otomatik ayarına geri verir.</summary>
        void SetAuto(bool fan1, bool fan2);
    }

    public class FanHardwareException : Exception
    {
        public FanHardwareException(string message) : base(message) { }
    }

    /// <summary>
    /// Clevo / Monster dizüstülerin fan denetleyicisine (EC) erişim.
    ///
    /// Kendi sürücüsünü yüklemez: Windows'ta zaten kurulu olan, üreticinin imzalı "Acpi Bridge"
    /// sürücüsüne (ACPI\CLV0001) Control Center'ın gönderdiği isteklerin aynısını gönderir.
    /// Komutların anlamı bu makinenin BIOS'undan (DSDT, _SB.DCHU._DSM) doğrulandı:
    ///   12  = fan devri, gücü ve sıcaklıkları oku
    ///   104 = fan gücünü elle ayarla (1. bayt: 1. fan, 2. bayt: 2. fan)
    ///   105 = fanı otomatiğe ver     (bit 0: 1. fan, bit 1: 2. fan)
    /// </summary>
    public sealed class ClevoHardware : IFanHardware
    {
        const uint CmdRead = 12, CmdManual = 104, CmdAuto = 105;
        const uint IoctlEvaluate = 0x00322400;
        const int InputSize = 1056, OutputSize = 1036, ArgumentSize = 256;
        const uint EcBusy = 0x80000002;     // BIOS kilidi alamadı, tekrar denenmeli
        const double RpmConstant = 60.0 / 5.56521739130435E-05 * 2.0;

        static Guid interfaceGuid = new Guid("86994c74-ad43-4812-b7e7-0c420b5c5fd7");
        static readonly Guid dsmGuid = new Guid("93f224e4-fbdc-4bbf-add6-db71bdc0afad");

        readonly object gate = new object();
        string devicePath;      // ilk çağrıda bulunur; Windows yeni açılırken sürücü biraz geç gelebilir

        public FanStatus Read()
        {
            byte[] d = Evaluate(CmdRead, 0, true);
            var s = new FanStatus();
            s.Rpm1 = ToRpm(d[2] << 8 | d[3]);
            s.Rpm2 = ToRpm(d[4] << 8 | d[5]);
            s.Duty1 = d[16];
            s.CpuTemp = d[18];
            s.Duty2 = d[19];
            s.GpuTemp = d[21];
            return s;
        }

        public void SetManual(int duty1, int duty2)
        {
            Command(CmdManual, (uint)(Clamp(duty1) | Clamp(duty2) << 8));
        }

        public void SetAuto(bool fan1, bool fan2)
        {
            uint mask = (fan1 ? 1u : 0u) | (fan2 ? 2u : 0u);
            if (mask != 0) Command(CmdAuto, mask);
        }

        static int Clamp(int duty) { return Math.Max(0, Math.Min(255, duty)); }

        static int ToRpm(int raw) { return raw == 0 ? 0 : (int)Math.Round(RpmConstant / raw); }

        void Command(uint command, uint argument)
        {
            byte[] d = Evaluate(command, argument, false);
            // BIOS başarılı komutta komutun kendi numarasını döndürür.
            if (BitConverter.ToUInt32(d, 0) != command)
                throw new FanHardwareException("Fan denetleyicisi komutu kabul etmedi (" + command + ").");
        }

        byte[] Evaluate(uint command, uint argument, bool expectBuffer)
        {
            lock (gate)
            {
                for (int attempt = 0; ; attempt++)
                {
                    byte[] result = EvaluateOnce(command, argument, expectBuffer);
                    if (result != null) return result;
                    if (attempt == 4) throw new FanHardwareException("Fan denetleyicisi meşgul, yanıt vermedi.");
                    Thread.Sleep(40);
                }
            }
        }

        /// <summary>Tek bir ACPI çağrısı yapar; EC meşgulse null döner.</summary>
        byte[] EvaluateOnce(uint command, uint argument, bool expectBuffer)
        {
            if (devicePath == null) devicePath = FindDevice();
            if (devicePath == null)
                throw new FanHardwareException("Bu bilgisayarda Monster/Clevo fan sürücüsü (Acpi Bridge) bulunamadı.");

            var input = new byte[InputSize];
            Buffer.BlockCopy(dsmGuid.ToByteArray(), 0, input, 0, 16);
            // 16..19: sürüm = 0
            input[20] = (byte)'_'; input[21] = (byte)'D'; input[22] = (byte)'S'; input[23] = (byte)'M';
            Put32(input, 24, command);
            Put16(input, 28, ArgumentSize + 4);     // paketin boyu
            Put16(input, 30, 2);                    // ACPI_METHOD_ARGUMENT_BUFFER
            Put16(input, 32, ArgumentSize);
            Put32(input, 34, argument);

            var output = new byte[OutputSize];
            uint returned;
            using (SafeFileHandle h = CreateFile(devicePath, 0xC0000000, 3, IntPtr.Zero, 3, 0x80, IntPtr.Zero))
            {
                if (h.IsInvalid)
                {
                    int error = Marshal.GetLastWin32Error();
                    devicePath = null;      // sürücü yeniden yüklendiyse bir sonraki denemede baştan ara
                    throw new FanHardwareException("Fan sürücüsü açılamadı (hata " + error + ").");
                }
                if (!DeviceIoControl(h, IoctlEvaluate, input, input.Length, output, output.Length, out returned, IntPtr.Zero))
                    throw new FanHardwareException("Fan sürücüsü yanıt vermedi (hata " + Marshal.GetLastWin32Error() + ").");
            }

            // Yanıt: "AeoB" imzası, uzunluk, öğe sayısı, sonra [tür:2][boy:2][veri...]
            if (returned < 20 || BitConverter.ToUInt32(output, 0) != 0x426F6541 || BitConverter.ToUInt32(output, 8) < 1)
                throw new FanHardwareException("Fan sürücüsünden beklenmeyen yanıt geldi.");
            int type = BitConverter.ToUInt16(output, 12), length = BitConverter.ToUInt16(output, 14);
            if (type == 0 && BitConverter.ToUInt32(output, 16) == EcBusy) return null;
            if (expectBuffer ? (type != 2 || length < 32) : (type != 0 || length < 4))
                throw new FanHardwareException("Fan sürücüsünden beklenmeyen yanıt geldi.");
            var data = new byte[length];
            Buffer.BlockCopy(output, 16, data, 0, Math.Min(length, output.Length - 16));
            return data;
        }

        static void Put16(byte[] b, int at, int v) { b[at] = (byte)v; b[at + 1] = (byte)(v >> 8); }
        static void Put32(byte[] b, int at, uint v) { Put16(b, at, (int)(v & 0xFFFF)); Put16(b, at + 2, (int)(v >> 16)); }

        static string FindDevice()
        {
            int length;
            if (CM_Get_Device_Interface_List_Size(out length, ref interfaceGuid, null, 0) != 0 || length <= 1) return null;
            var buffer = new char[length];
            if (CM_Get_Device_Interface_List(ref interfaceGuid, null, buffer, length, 0) != 0) return null;
            int end = Array.IndexOf(buffer, '\0');
            return end > 0 ? new string(buffer, 0, end) : null;
        }

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_Interface_List_SizeW")]
        static extern int CM_Get_Device_Interface_List_Size(out int length, ref Guid guid, string deviceId, uint flags);

        [DllImport("cfgmgr32.dll", CharSet = CharSet.Unicode, EntryPoint = "CM_Get_Device_Interface_ListW")]
        static extern int CM_Get_Device_Interface_List(ref Guid guid, string deviceId, [Out] char[] buffer, int length, uint flags);

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true, EntryPoint = "CreateFileW")]
        static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(SafeFileHandle device, uint code, byte[] input, int inputSize, byte[] output, int outputSize, out uint returned, IntPtr overlapped);
    }
}
