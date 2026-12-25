using System;
using System.Drawing;
using System.Text;
using PowerTray;

public static class SelfTest
{
    static int failed;

    static void Check(string name, bool ok)
    {
        Console.WriteLine((ok ? "PASS  " : "FAIL  ") + name);
        if (!ok) failed++;
    }

    static void Eq(string name, object expected, object actual)
    {
        bool ok = Equals(expected, actual);
        Check(ok ? name : name + "（預期 " + expected + "，實際 " + actual + "）", ok);
    }

    static Readings Ac(long? cpu, long? gpu, long? chg)
    {
        return new Readings { OnAc = true, CpuMw = cpu, GpuMw = gpu, ChargeMw = chg };
    }

    public static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        PowerTests();
        TrayIconTests();
        AutoStartTests();
        DrainTests();
        Console.WriteLine(failed == 0 ? "全部通過" : failed + " 項失敗");
        return failed == 0 ? 0 : 1;
    }

    static void PowerTests()
    {
        // 用電池：直接顯示放電功率
        Display d = Power.Compute(new Readings { OnAc = false, DischargeMw = 54112, RemainingSec = 8100 });
        Eq("電池：數字", "54", d.Text);
        Eq("電池：顏色", Power.BatteryColor, d.Color);
        Eq("電池：提示", "54.1 W（電池）\n剩餘約 2 小時 15 分", d.Tooltip);

        // 剩餘不到 1 小時只顯示分鐘；Windows 還沒算出來時顯示計算中
        d = Power.Compute(new Readings { OnAc = false, DischargeMw = 54112, RemainingSec = 2700 });
        Eq("電池：剩餘 45 分", "54.1 W（電池）\n剩餘約 45 分", d.Tooltip);
        d = Power.Compute(new Readings { OnAc = false, DischargeMw = 54112 });
        Eq("電池：剩餘計算中", "54.1 W（電池）\n剩餘時間計算中", d.Tooltip);

        // 插電＋充電中：(14.93 + 10.31 + 15 + 53.521) / 0.87 = 107.77
        d = Power.Compute(Ac(14930, 10310, 53521));
        Eq("插電充電：數字", "108", d.Text);
        Eq("插電充電：顏色", Power.EstimateColor, d.Color);
        Eq("插電充電：提示",
            "估計插座 107.8 W\nCPU 14.9\n顯卡 10.3\n其他 15\n充電 53.5\n變壓器損耗 14.0", d.Tooltip);

        // 插電、電池已充滿：40.24 / 0.87 = 46.25
        d = Power.Compute(Ac(14930, 10310, 0));
        Eq("插電充滿：數字", "46", d.Text);
        Check("插電充滿：提示含 46.3 W 與充電 0.0",
            d.Tooltip.StartsWith("估計插座 46.3 W") && d.Tooltip.Contains("\n充電 0.0\n"));

        // 插電、讀不到顯卡：顯卡當 0，(14.93 + 15 + 53.521) / 0.87 = 95.92
        d = Power.Compute(Ac(14930, null, 53521));
        Eq("讀不到顯卡：數字", "96", d.Text);
        Check("讀不到顯卡：提示註明", d.Tooltip.Contains("\n顯卡 讀不到\n"));

        // 讀不到電池狀態
        d = Power.Compute(new Readings());
        Eq("讀不到電池狀態：數字", "?", d.Text);
        Eq("讀不到電池狀態：提示", "讀不到電池狀態", d.Tooltip);

        // Review Focus 2：剛拔電源時放電值暫時是 0
        d = Power.Compute(new Readings { OnAc = false, DischargeMw = 0 });
        Eq("放電 0：數字", "?", d.Text);
        Eq("放電 0：提示", "電池數據更新中", d.Tooltip);

        // Review Focus 3：WMI 的「未知」值
        d = Power.Compute(new Readings { OnAc = false, DischargeMw = 0xFFFFFFFFL });
        Eq("放電未知值：數字", "?", d.Text);
        Eq("放電未知值：提示", "讀不到電池放電功率", d.Tooltip);
        d = Power.Compute(Ac(14930, 10310, 0xFFFFFFFFL));
        Check("充電未知值：視為讀不到", d.Tooltip.Contains("\n充電 讀不到\n"));

        // Review Focus 1：最差情況提示文字長度
        d = Power.Compute(Ac(150000, 115000, 99000));
        Check("提示文字 ≤ 63 字（實際 " + d.Tooltip.Length + "）", d.Tooltip.Length <= 63);
    }

    static void TrayIconTests()
    {
        using (Bitmap bmp = new Bitmap(16, 16))
        using (Graphics g = Graphics.FromImage(bmp))
        {
            // Review Focus 4：三位數也要放得下
            foreach (string t in new[] { "8", "54", "188", "?" })
            {
                float px = TrayIcon.FitFontPx(g, t, 16);
                Check("16px 圖示放得下「" + t + "」", TrayIcon.Measure(g, t, px).Width <= 16);
            }
            Check("兩位數字夠大（≥ 10px）", TrayIcon.FitFontPx(g, "54", 16) >= 10);
        }

        IntPtr h = TrayIcon.Render("108", Power.EstimateColor, 24);
        Check("24px 圖示產生成功", h != IntPtr.Zero);
        Check("圖示資源可釋放", TrayIcon.DestroyIcon(h));
    }

    static void DrainTests()
    {
        // 偵測：插著電，但電池剩餘電量往下跳（電量約每 0.85 Wh 才更新一次）
        DrainDetector det = new DrainDetector();
        DateTime t0 = new DateTime(2026, 12, 19, 18, 0, 0);
        Check("剛插電：還不知道", !det.Update(true, 50000, t0));
        Check("電量沒變：不算放電", !det.Update(true, 50000, t0.AddSeconds(40)));
        Check("電量下降：判定放電", det.Update(true, 49147, t0.AddSeconds(45)));
        Check("5 分鐘內電量沒再變：仍算放電", det.Update(true, 49147, t0.AddSeconds(300)));
        Check("超過 5 分鐘沒變：不再算放電", !det.Update(true, 49147, t0.AddSeconds(360)));
        det.Update(true, 48294, t0.AddSeconds(400));
        Check("電量上升：真的在充電", !det.Update(true, 49147, t0.AddSeconds(450)));
        det.Update(true, 48294, t0.AddSeconds(500));
        Check("拔掉電源：重新開始", !det.Update(false, 47441, t0.AddSeconds(510)));
        Check("再插上：要重新觀察", !det.Update(true, 46588, t0.AddSeconds(520)));

        // 顯示：放電中時，回報的「充電功率」其實是放電量，當成電池實測顯示
        Display d = Power.Compute(new Readings { OnAc = true, AcDraining = true, ChargeMw = 57200, CapacityMwh = 35834, CpuMw = 20000, GpuMw = 10000 });
        Eq("假充電：數字", "57", d.Text);
        Eq("假充電：顏色", Power.BatteryColor, d.Color);
        Eq("假充電：提示", "57.2 W（電池）\n充電器供電不足，電池放電中\n剩餘約 37 分", d.Tooltip); // 35834 / 57200 小時 = 37.6 分
        d = Power.Compute(new Readings { OnAc = true, AcDraining = true, ChargeMw = 57200 });
        Eq("假充電、讀不到電量：提示", "57.2 W（電池）\n充電器供電不足，電池放電中\n剩餘時間計算中", d.Tooltip);
    }

    static void AutoStartTests()
    {
        string ps1 = @"C:\Users\me\OneDrive\Desktop\power consumption\PowerTray.ps1";
        string cmd = AutoStart.Command(ps1);
        Check("路徑有空白時加引號", cmd.EndsWith("-File \"" + ps1 + "\""));
        Check("用無視窗主控台啟動", cmd.StartsWith("conhost.exe --headless powershell.exe "));
        Check("同一路徑（大小寫不同）視為已啟用", AutoStart.Matches(cmd.ToUpperInvariant(), ps1));
        // Review Focus 5：搬家後，舊路徑不算已啟用
        Check("舊路徑視為未啟用", !AutoStart.Matches(AutoStart.Command(@"C:\old\PowerTray.ps1"), ps1));
        Check("沒有登錄值視為未啟用", !AutoStart.Matches(null, ps1));
    }
}
