using System;
using System.Drawing;
using System.Globalization;

namespace PowerTray
{
    // 原始讀數，單位 mW；null 代表讀不到
    public class Readings
    {
        public bool? OnAc;
        public long? DischargeMw;
        public long? ChargeMw;
        public long? CpuMw;
        public long? GpuMw;
        public long? RemainingSec; // Windows 估計的電池剩餘秒數；null 代表還沒算出來
        public long? CapacityMwh;  // 電池剩餘電量
        public bool AcDraining;    // 插著電但電量在下降（充電器供電不足）
    }

    // 插著電時，電池晶片仍說「充電中」，但剩餘電量其實在往下跳：代表充電器供電不足。
    // 實測這台電腦在這種情況下，ChargeRate 回報的其實是放電量。
    public class DrainDetector
    {
        // shortcut: 電量約每 0.85 Wh 才更新一次，淨放電很小時兩次更新可能超過 5 分鐘，中間會暫時顯示回估計值
        static readonly TimeSpan Window = TimeSpan.FromMinutes(5);
        bool? lastOnAc;
        long? lastCap;
        bool lastWasDrop;
        DateTime lastChangeAt;

        public bool Update(bool? onAc, long? capMwh, DateTime now)
        {
            if (onAc != lastOnAc) // 插拔電源時重新觀察
            {
                lastOnAc = onAc;
                lastCap = capMwh;
                lastWasDrop = false;
                return false;
            }
            if (onAc != true || capMwh == null) { lastCap = capMwh; return false; }
            if (lastCap != null && capMwh != lastCap)
            {
                lastWasDrop = capMwh < lastCap;
                lastChangeAt = now;
            }
            lastCap = capMwh;
            return lastWasDrop && now - lastChangeAt <= Window;
        }
    }

    public class Display
    {
        public string Text;    // 畫在圖示上的整數瓦數，或 "?"
        public Color Color;
        public string Tooltip;
    }

    public static class Power
    {
        public const double OtherW = 15.0;            // 螢幕、記憶體、SSD、風扇等推估值
        public const double AdapterEfficiency = 0.87; // A22-280P1B，Level VI 下限 87.5% 再略往下取
        const long MaxValidMw = 500000;               // 超過 500 W 視為感測器的「未知」值
        public static readonly Color BatteryColor = Color.White;
        public static readonly Color EstimateColor = Color.FromArgb(255, 176, 32);

        public static Display Compute(Readings r)
        {
            if (r.OnAc == null) return Unknown("讀不到電池狀態");

            if (r.OnAc == false)
            {
                long? d = Valid(r.DischargeMw);
                if (d == null) return Unknown("讀不到電池放電功率");
                if (d == 0) return Unknown("電池數據更新中");
                double w = d.Value / 1000.0;
                return Make(w, BatteryColor, F(w) + " W（電池）\n" + Remaining(r.RemainingSec));
            }

            if (r.AcDraining)
            {
                long? out_ = Valid(r.ChargeMw) > 0 ? Valid(r.ChargeMw) : Valid(r.DischargeMw);
                if (out_ != null && out_ > 0)
                {
                    double w = out_.Value / 1000.0;
                    long? sec = r.CapacityMwh > 0 ? r.CapacityMwh * 3600 / out_ : null;
                    return Make(w, BatteryColor, F(w) + " W（電池）\n充電器供電不足，電池放電中\n" + Remaining(sec));
                }
            }

            long? cpu = Valid(r.CpuMw);
            long? gpu = Valid(r.GpuMw);
            long? chg = Valid(r.ChargeMw);
            double dc = (Or0(cpu) + Or0(gpu) + Or0(chg)) / 1000.0 + OtherW;
            double wall = dc / AdapterEfficiency;
            string tip = "估計插座 " + F(wall) + " W"
                + "\nCPU " + Part(cpu)
                + "\n顯卡 " + Part(gpu)
                + "\n其他 " + OtherW.ToString(CultureInfo.InvariantCulture)
                + "\n充電 " + Part(chg)
                + "\n變壓器損耗 " + F(wall - dc);
            return Make(wall, EstimateColor, tip);
        }

        static long? Valid(long? mw)
        {
            return mw != null && mw >= 0 && mw <= MaxValidMw ? mw : null;
        }

        static string Remaining(long? sec)
        {
            if (sec == null || sec <= 0) return "剩餘時間計算中";
            long h = sec.Value / 3600, m = sec.Value % 3600 / 60;
            return h > 0 ? "剩餘約 " + h + " 小時 " + m + " 分" : "剩餘約 " + m + " 分";
        }

        static long Or0(long? v) { return v ?? 0; }

        static string Part(long? mw) { return mw == null ? "讀不到" : F(mw.Value / 1000.0); }

        static string F(double w) { return w.ToString("0.0", CultureInfo.InvariantCulture); }

        static Display Make(double w, Color c, string tip)
        {
            long rounded = (long)Math.Round(w, MidpointRounding.AwayFromZero);
            return new Display { Text = rounded.ToString(CultureInfo.InvariantCulture), Color = c, Tooltip = tip };
        }

        static Display Unknown(string why)
        {
            return new Display { Text = "?", Color = BatteryColor, Tooltip = why };
        }
    }
}
