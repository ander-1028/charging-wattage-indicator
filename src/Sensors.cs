using System;
using System.Diagnostics;
using System.IO;
using System.Management;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace PowerTray
{
    class Sensors
    {
        readonly ManagementObjectSearcher battery = new ManagementObjectSearcher(
            @"root\wmi", "SELECT PowerOnline, DischargeRate, ChargeRate, RemainingCapacity FROM BatteryStatus");
        PerformanceCounter cpu;
        IntPtr gpu = IntPtr.Zero;
        bool nvmlMissing;
        bool nvmlLoaded;
        readonly DrainDetector drain = new DrainDetector();

        public Readings Read()
        {
            Readings r = new Readings();
            ReadBattery(r);
            r.AcDraining = drain.Update(r.OnAc, r.CapacityMwh, DateTime.Now);
            if (r.OnAc == true)
            {
                r.CpuMw = ReadCpu();
                r.GpuMw = ReadGpu();
            }
            else
            {
                ReleaseGpu(); // 用電池時放開顯卡，讓它能休眠
                int sec = SystemInformation.PowerStatus.BatteryLifeRemaining; // Windows 自己的估計，-1 代表還在算
                if (sec > 0) r.RemainingSec = sec;
            }
            return r;
        }

        // shortcut: 只讀第一顆電池，這台筆電只有一顆；換到雙電池機器時要加總
        void ReadBattery(Readings r)
        {
            try
            {
                using (ManagementObjectCollection all = battery.Get())
                {
                    foreach (ManagementObject mo in all)
                    {
                        using (mo)
                        {
                            r.OnAc = (bool)mo["PowerOnline"];
                            r.DischargeMw = Convert.ToInt64(mo["DischargeRate"]);
                            r.ChargeMw = Convert.ToInt64(mo["ChargeRate"]);
                            r.CapacityMwh = Convert.ToInt64(mo["RemainingCapacity"]);
                        }
                        return;
                    }
                }
            }
            catch (Exception) { }
        }

        long? ReadCpu()
        {
            try
            {
                if (cpu == null) cpu = new PerformanceCounter("Energy Meter", "Power", "rapl_package0_pkg", true);
                return (long)cpu.NextValue();
            }
            catch (Exception)
            {
                cpu = null;
                return null;
            }
        }

        long? ReadGpu()
        {
            if (nvmlMissing) return null;
            // 先用完整路徑從系統資料夾載入，下面的 DllImport 就會用這一份；
            // 否則沒裝 NVIDIA 驅動時，Windows 會到目前資料夾和 PATH 裡找同名檔案，可能載入別人放的假元件
            if (!nvmlLoaded)
            {
                if (LoadLibrary(Path.Combine(Environment.SystemDirectory, "nvml.dll")) == IntPtr.Zero)
                {
                    nvmlMissing = true;
                    return null;
                }
                nvmlLoaded = true;
            }
            try
            {
                if (gpu == IntPtr.Zero)
                {
                    if (nvmlInit_v2() != 0) return null;
                    IntPtr h;
                    if (nvmlDeviceGetHandleByIndex_v2(0, out h) != 0)
                    {
                        nvmlShutdown();
                        return null;
                    }
                    gpu = h;
                }
                uint mw;
                if (nvmlDeviceGetPowerUsage(gpu, out mw) != 0)
                {
                    ReleaseGpu(); // 下一輪重新初始化，避免一次失敗後一直讀不到
                    return null;
                }
                return mw;
            }
            catch (DllNotFoundException) { nvmlMissing = true; return null; }
            catch (EntryPointNotFoundException) { nvmlMissing = true; return null; }
            catch (Exception) { ReleaseGpu(); return null; }
        }

        void ReleaseGpu()
        {
            if (gpu == IntPtr.Zero) return;
            nvmlShutdown();
            gpu = IntPtr.Zero;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern IntPtr LoadLibrary(string path);

        [DllImport("nvml.dll")] static extern int nvmlInit_v2();
        [DllImport("nvml.dll")] static extern int nvmlShutdown();
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetPowerUsage(IntPtr device, out uint milliwatts);
    }
}
