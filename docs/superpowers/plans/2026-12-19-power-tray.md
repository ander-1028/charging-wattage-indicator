# 工作列耗電顯示程式 Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 在 Windows 通知區放一個圖示，圖示本身畫出目前的耗電瓦數；用電池時是白色實測值，插電時是橘黃色的插座端估計值。

**Architecture:** 純 C#（.NET Framework 4.x WinForms），用 Windows 內建的 `csc.exe` 編譯，不需安裝任何東西。計算邏輯（`Power.Compute`）、圖示繪製（`TrayIcon`）、開機啟動（`AutoStart`）都是可單獨測試的小單元，另外編成 `PowerTrayTest.exe` 跑自我測試；讀硬體（`Sensors`）和通知區程式本體（`Program`）只在實機驗證。

**Tech Stack:** C# 5、.NET Framework 4.x、WinForms `NotifyIcon`、WMI（`System.Management`）、效能計數器、`nvml.dll`（P/Invoke）

**Spec:** `docs/superpowers/specs/2026-12-19-power-tray-design.md`

## Global Constraints

- 編譯器：`%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe`，只支援 **C# 5**：不可用 `$"..."`、`?.`、`=>` 寫的成員、`out var`、`nameof`
- 編譯參數一定要有 `/codepage:65001`（原始碼是無 BOM 的 UTF-8，少了它中文字串會變亂碼）和 `/platform:x64`（`nvml.dll` 是 64 位元）
- 不需要管理員權限、不安裝任何套件、不用 NuGet
- 更新間隔 2000 ms
- 其他零件 `15` W；變壓器效率 `0.87`；電池顏色白色；估計值顏色 `RGB(255, 176, 32)`
- 提示文字（`NotifyIcon.Text`）最多 63 個字元，超過 .NET 會丟出例外
- 用電池時不讀顯卡，並釋放 NVML，讓獨立顯卡能休眠
- 這個資料夾不是 git 專案：所有「提交」步驟略過

## Review Focus

1. **提示文字超過 63 字** → `NotifyIcon.Text` 丟例外、程式當掉。預期：三位數瓦數的最差情況也不超過。（Task 1 測試）
2. **剛拔掉電源的幾秒內，電池回報放電 0 mW** → 不該顯示「0」。預期：顯示「?」，提示「電池數據更新中」。（Task 1 測試）
3. **WMI 回傳「未知」值 0xFFFFFFFF** → 不該顯示 4294967 W。預期：超過 500 W 一律視為讀不到。（Task 1 測試）
4. **三位數瓦數（例如 108）擠在 16×16 的圖示裡** → 不該被切掉。預期：字自動縮小到放得下，兩位數仍維持清楚的大字。（Task 2 測試）
5. **啟用開機啟動後，exe 被移到別的資料夾** → 選單不該仍顯示「已勾選」。預期：登錄檔路徑和目前 exe 路徑不同時，視為未啟用，再點一次就會改寫成新路徑。（Task 3 測試）

---

## File Structure

| 檔案 | 責任 |
|---|---|
| `src/Power.cs` | `Readings`（原始讀數）、`Display`（要顯示的內容）、`Power.Compute`（純計算，無硬體相依） |
| `src/TrayIcon.cs` | 把數字畫成指定像素大小的圖示（HICON），以及釋放圖示資源 |
| `src/AutoStart.cs` | 讀寫 `HKCU\...\Run` 登錄值 |
| `src/Sensors.cs` | 讀電池（WMI）、CPU（效能計數器）、顯卡（NVML） |
| `src/Program.cs` | 程式進入點、只允許開一個、通知區圖示、計時器、右鍵選單 |
| `tests/SelfTest.cs` | 自我測試主程式 |
| `build.cmd` | 編譯測試程式 → 執行測試 → 編譯正式程式 |
| `bin/` | 編譯輸出（`PowerTrayTest.exe`、`PowerTray.exe`） |

所有指令都在專案根目錄執行。從 PowerShell 執行編譯：`cmd /c build.cmd`。

---

### Task 1: 計算邏輯 `Power.Compute` 與自我測試骨架

**Files:**
- Create: `tests/SelfTest.cs`
- Create: `build.cmd`
- Create: `src/Power.cs`

**Interfaces:**
- Consumes: 無
- Produces:
  - `class PowerTray.Readings { bool? OnAc; long? DischargeMw; long? ChargeMw; long? CpuMw; long? GpuMw; }`（單位 mW；`null` = 讀不到）
  - `class PowerTray.Display { string Text; Color Color; string Tooltip; }`
  - `static Display PowerTray.Power.Compute(Readings r)`
  - 常數 `Power.OtherW`、`Power.AdapterEfficiency`、`Power.BatteryColor`、`Power.EstimateColor`

- [ ] **Step 1: 寫測試**

建立 `tests/SelfTest.cs`：

```csharp
using System;
using System.Drawing;
using System.Text;
using PowerTray;

static class SelfTest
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

    static int Main()
    {
        Console.OutputEncoding = Encoding.UTF8;
        PowerTests();
        Console.WriteLine(failed == 0 ? "全部通過" : failed + " 項失敗");
        return failed == 0 ? 0 : 1;
    }

    static void PowerTests()
    {
        // 用電池：直接顯示放電功率
        Display d = Power.Compute(new Readings { OnAc = false, DischargeMw = 54112 });
        Eq("電池：數字", "54", d.Text);
        Eq("電池：顏色", Power.BatteryColor, d.Color);
        Eq("電池：提示", "54.1 W（電池實測）", d.Tooltip);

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
}
```

建立 `build.cmd`（目前只編譯並執行測試）：

```bat
@echo off
setlocal
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set OPTS=/nologo /codepage:65001 /platform:x64 /r:System.Drawing.dll
if not exist bin mkdir bin

"%CSC%" %OPTS% /target:exe /out:bin\PowerTrayTest.exe src\Power.cs tests\SelfTest.cs || exit /b 1
bin\PowerTrayTest.exe || exit /b 1
```

- [ ] **Step 2: 執行，確認失敗**

Run: `cmd /c build.cmd`
Expected: 編譯失敗，錯誤訊息類似 `error CS2001: Source file 'src\Power.cs' could not be found`

- [ ] **Step 3: 實作**

建立 `src/Power.cs`：

```csharp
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
                return Make(w, BatteryColor, F(w) + " W（電池實測）");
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
```

- [ ] **Step 4: 執行，確認通過**

Run: `cmd /c build.cmd`
Expected: 每一行都是 `PASS`，最後一行 `全部通過`，結束代碼 0

- [ ] **Step 5: 提交**：略過（不是 git 專案）

---

### Task 2: 圖示繪製 `TrayIcon`

**Files:**
- Create: `src/TrayIcon.cs`
- Modify: `tests/SelfTest.cs`（`Main` 加一行呼叫、新增 `TrayIconTests`）
- Modify: `build.cmd`（測試編譯加入 `src\TrayIcon.cs`）

**Interfaces:**
- Consumes: `Power.EstimateColor`（Task 1）
- Produces:
  - `static IntPtr PowerTray.TrayIcon.Render(string text, Color color, int sizePx)`：回傳 HICON，呼叫端用完要 `DestroyIcon`
  - `static bool PowerTray.TrayIcon.DestroyIcon(IntPtr hIcon)`
  - `static float PowerTray.TrayIcon.FitFontPx(Graphics g, string text, int sizePx)`
  - `static SizeF PowerTray.TrayIcon.Measure(Graphics g, string text, float px)`

- [ ] **Step 1: 寫測試**

在 `tests/SelfTest.cs` 的 `Main` 裡，`PowerTests();` 下面加一行：

```csharp
        TrayIconTests();
```

並在 `SelfTest` 類別內（`PowerTests` 方法後面）加入：

```csharp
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
```

`build.cmd` 的測試編譯那一行改成：

```bat
"%CSC%" %OPTS% /target:exe /out:bin\PowerTrayTest.exe src\Power.cs src\TrayIcon.cs tests\SelfTest.cs || exit /b 1
```

- [ ] **Step 2: 執行，確認失敗**

Run: `cmd /c build.cmd`
Expected: 編譯失敗，`error CS2001: Source file 'src\TrayIcon.cs' could not be found`

- [ ] **Step 3: 實作**

建立 `src/TrayIcon.cs`：

```csharp
using System;
using System.Drawing;
using System.Drawing.Text;
using System.Runtime.InteropServices;

namespace PowerTray
{
    public static class TrayIcon
    {
        const string FontName = "Segoe UI";

        [DllImport("user32.dll")]
        public static extern bool DestroyIcon(IntPtr hIcon);

        // 從圖示高度的 90% 開始縮，直到文字寬度放得進圖示
        public static float FitFontPx(Graphics g, string text, int sizePx)
        {
            float px = sizePx * 0.9f;
            while (px > 4 && Measure(g, text, px).Width > sizePx) px -= 0.5f;
            return px;
        }

        public static SizeF Measure(Graphics g, string text, float px)
        {
            using (Font f = new Font(FontName, px, FontStyle.Bold, GraphicsUnit.Pixel))
                return g.MeasureString(text, f, PointF.Empty, StringFormat.GenericTypographic);
        }

        public static IntPtr Render(string text, Color color, int sizePx)
        {
            using (Bitmap bmp = new Bitmap(sizePx, sizePx))
            using (Graphics g = Graphics.FromImage(bmp))
            {
                g.TextRenderingHint = TextRenderingHint.AntiAlias; // 透明底不能用 ClearType，會有彩色毛邊
                float px = FitFontPx(g, text, sizePx);
                using (Font f = new Font(FontName, px, FontStyle.Bold, GraphicsUnit.Pixel))
                using (SolidBrush b = new SolidBrush(color))
                using (StringFormat sf = new StringFormat(StringFormat.GenericTypographic))
                {
                    sf.Alignment = StringAlignment.Center;
                    sf.LineAlignment = StringAlignment.Center;
                    g.DrawString(text, f, b, new RectangleF(0, 0, sizePx, sizePx), sf);
                }
                return bmp.GetHicon();
            }
        }
    }
}
```

- [ ] **Step 4: 執行，確認通過**

Run: `cmd /c build.cmd`
Expected: 全部 `PASS`，最後一行 `全部通過`

- [ ] **Step 5: 提交**：略過

---

### Task 3: 開機自動啟動 `AutoStart`

**Files:**
- Create: `src/AutoStart.cs`
- Modify: `tests/SelfTest.cs`（`Main` 加一行呼叫、新增 `AutoStartTests`）
- Modify: `build.cmd`（測試編譯加入 `src\AutoStart.cs`）

**Interfaces:**
- Consumes: 無
- Produces:
  - `static string PowerTray.AutoStart.Command(string exePath)`：回傳加上雙引號的路徑
  - `static bool PowerTray.AutoStart.Matches(object regValue, string exePath)`
  - `static bool PowerTray.AutoStart.IsEnabled(string exePath)`
  - `static void PowerTray.AutoStart.Set(bool on, string exePath)`

- [ ] **Step 1: 寫測試**

在 `tests/SelfTest.cs` 的 `Main` 裡，`TrayIconTests();` 下面加一行：

```csharp
        AutoStartTests();
```

並在 `SelfTest` 類別內加入（只測純函式，不碰真正的登錄檔）：

```csharp
    static void AutoStartTests()
    {
        string exe = @"C:\Users\me\OneDrive\Desktop\power consumption\bin\PowerTray.exe";
        Eq("路徑有空白時加引號", "\"" + exe + "\"", AutoStart.Command(exe));
        Check("同一路徑（大小寫不同）視為已啟用", AutoStart.Matches("\"" + exe.ToUpperInvariant() + "\"", exe));
        // Review Focus 5：exe 搬家後，舊路徑不算已啟用
        Check("舊路徑視為未啟用", !AutoStart.Matches("\"C:\\old\\PowerTray.exe\"", exe));
        Check("沒有登錄值視為未啟用", !AutoStart.Matches(null, exe));
    }
```

`build.cmd` 的測試編譯那一行改成：

```bat
"%CSC%" %OPTS% /target:exe /out:bin\PowerTrayTest.exe src\Power.cs src\TrayIcon.cs src\AutoStart.cs tests\SelfTest.cs || exit /b 1
```

- [ ] **Step 2: 執行，確認失敗**

Run: `cmd /c build.cmd`
Expected: 編譯失敗，`error CS2001: Source file 'src\AutoStart.cs' could not be found`

- [ ] **Step 3: 實作**

建立 `src/AutoStart.cs`：

```csharp
using System;
using Microsoft.Win32;

namespace PowerTray
{
    public static class AutoStart
    {
        const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        const string Name = "PowerTray";

        public static string Command(string exePath) { return "\"" + exePath + "\""; }

        public static bool Matches(object regValue, string exePath)
        {
            string s = regValue as string;
            return s != null && string.Equals(s, Command(exePath), StringComparison.OrdinalIgnoreCase);
        }

        public static bool IsEnabled(string exePath)
        {
            using (RegistryKey k = Registry.CurrentUser.OpenSubKey(RunKey))
                return k != null && Matches(k.GetValue(Name), exePath);
        }

        public static void Set(bool on, string exePath)
        {
            using (RegistryKey k = Registry.CurrentUser.CreateSubKey(RunKey))
            {
                if (on) k.SetValue(Name, Command(exePath));
                else k.DeleteValue(Name, false);
            }
        }
    }
}
```

- [ ] **Step 4: 執行，確認通過**

Run: `cmd /c build.cmd`
Expected: 全部 `PASS`，最後一行 `全部通過`

- [ ] **Step 5: 提交**：略過

---

### Task 4: 讀硬體 `Sensors` 與通知區程式本體

**Files:**
- Create: `src/Sensors.cs`
- Create: `src/Program.cs`
- Modify: `build.cmd`（加入正式程式的編譯）

**Interfaces:**
- Consumes: `Readings`、`Display`、`Power.Compute`（Task 1）；`TrayIcon.Render`、`TrayIcon.DestroyIcon`（Task 2）；`AutoStart.IsEnabled`、`AutoStart.Set`（Task 3）
- Produces: `bin\PowerTray.exe`；`class PowerTray.Sensors { Readings Read(); }`

這個 Task 讀的是真實硬體，沒有自動測試，靠 Step 4–6 的實機驗證。

- [ ] **Step 1: 寫 `src/Sensors.cs`**

```csharp
using System;
using System.Diagnostics;
using System.Management;
using System.Runtime.InteropServices;

namespace PowerTray
{
    class Sensors
    {
        readonly ManagementObjectSearcher battery = new ManagementObjectSearcher(
            @"root\wmi", "SELECT PowerOnline, DischargeRate, ChargeRate FROM BatteryStatus");
        PerformanceCounter cpu;
        IntPtr gpu = IntPtr.Zero;
        bool nvmlMissing;

        public Readings Read()
        {
            Readings r = new Readings();
            ReadBattery(r);
            if (r.OnAc == true)
            {
                r.CpuMw = ReadCpu();
                r.GpuMw = ReadGpu();
            }
            else
            {
                ReleaseGpu(); // 用電池時放開顯卡，讓它能休眠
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
                if (nvmlDeviceGetPowerUsage(gpu, out mw) != 0) return null;
                return mw;
            }
            catch (DllNotFoundException) { nvmlMissing = true; return null; }
            catch (EntryPointNotFoundException) { nvmlMissing = true; return null; }
        }

        void ReleaseGpu()
        {
            if (gpu == IntPtr.Zero) return;
            nvmlShutdown();
            gpu = IntPtr.Zero;
        }

        [DllImport("nvml.dll")] static extern int nvmlInit_v2();
        [DllImport("nvml.dll")] static extern int nvmlShutdown();
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetHandleByIndex_v2(uint index, out IntPtr device);
        [DllImport("nvml.dll")] static extern int nvmlDeviceGetPowerUsage(IntPtr device, out uint milliwatts);
    }
}
```

- [ ] **Step 2: 寫 `src/Program.cs`**

```csharp
using System;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace PowerTray
{
    static class Program
    {
        [DllImport("user32.dll")]
        static extern bool SetProcessDPIAware();

        [STAThread]
        static void Main()
        {
            bool first;
            using (new Mutex(true, "PowerTray_SingleInstance", out first))
            {
                if (!first) return;
                SetProcessDPIAware(); // 依螢幕縮放用實際像素畫圖示，否則 150% 縮放時會糊
                Application.EnableVisualStyles();
                Application.Run(new TrayApp());
            }
        }
    }

    class TrayApp : ApplicationContext
    {
        readonly NotifyIcon tray = new NotifyIcon();
        readonly Sensors sensors = new Sensors();
        readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer();
        readonly ToolStripMenuItem autoStart = new ToolStripMenuItem("開機自動啟動");
        IntPtr hIcon = IntPtr.Zero;

        public TrayApp()
        {
            autoStart.Checked = AutoStart.IsEnabled(Application.ExecutablePath);
            autoStart.Click += delegate
            {
                AutoStart.Set(!autoStart.Checked, Application.ExecutablePath);
                autoStart.Checked = AutoStart.IsEnabled(Application.ExecutablePath);
            };
            ContextMenuStrip menu = new ContextMenuStrip();
            menu.Items.Add(autoStart);
            menu.Items.Add("結束", null, delegate { ExitThread(); });
            tray.ContextMenuStrip = menu;

            UpdateIcon();
            tray.Visible = true;
            timer.Interval = 2000;
            timer.Tick += delegate { UpdateIcon(); };
            timer.Start();
        }

        void UpdateIcon()
        {
            Display d = Power.Compute(sensors.Read());
            IntPtr h = TrayIcon.Render(d.Text, d.Color, SystemInformation.SmallIconSize.Width);
            tray.Icon = Icon.FromHandle(h);
            tray.Text = d.Tooltip;
            if (hIcon != IntPtr.Zero) TrayIcon.DestroyIcon(hIcon); // 換上新圖示後才釋放舊的，避免資源越用越多
            hIcon = h;
        }

        protected override void ExitThreadCore()
        {
            timer.Stop();
            tray.Visible = false;
            tray.Dispose();
            base.ExitThreadCore();
        }
    }
}
```

- [ ] **Step 3: 更新 `build.cmd` 並編譯**

`build.cmd` 完整內容改成：

```bat
@echo off
setlocal
cd /d "%~dp0"
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set OPTS=/nologo /codepage:65001 /platform:x64 /r:System.Drawing.dll
if not exist bin mkdir bin

"%CSC%" %OPTS% /target:exe /out:bin\PowerTrayTest.exe src\Power.cs src\TrayIcon.cs src\AutoStart.cs tests\SelfTest.cs || exit /b 1
bin\PowerTrayTest.exe || exit /b 1

"%CSC%" %OPTS% /target:winexe /out:bin\PowerTray.exe /r:System.Windows.Forms.dll /r:System.Management.dll src\*.cs || exit /b 1
echo Built bin\PowerTray.exe
```

Run: `cmd /c build.cmd`
Expected: 測試全部 `PASS`、`全部通過`，最後一行 `Built bin\PowerTray.exe`，沒有任何 `error`

- [ ] **Step 4: 啟動並確認只會開一個**

Run:
```powershell
Start-Process ".\bin\PowerTray.exe"; Start-Sleep 3; Start-Process ".\bin\PowerTray.exe"; Start-Sleep 3; (Get-Process PowerTray).Count
```
Expected: `1`

- [ ] **Step 5: 確認圖示資源沒有越用越多**

Run:
```powershell
Add-Type -Namespace W -Name U -MemberDefinition '[DllImport("user32.dll")] public static extern uint GetGuiResources(IntPtr h, uint f);'
$p = Get-Process PowerTray; $a = [W.U]::GetGuiResources($p.Handle, 1); Start-Sleep 60; $b = [W.U]::GetGuiResources($p.Handle, 1); "USER objects: $a -> $b"
```
Expected: 前後相差不超過 2（60 秒內換了 30 次圖示，數量不應跟著增加）

- [ ] **Step 6: 請使用者做實機驗證**

這一步需要使用者操作，請他逐項確認：
1. 把圖示從「^」拖到工作列上
2. **插著電**：數字是橘黃色；滑鼠移上去，提示文字有 6 行（估計插座／CPU／顯卡／其他／充電／變壓器損耗），而且顯卡不是「讀不到」
3. **拔掉電源**：幾秒內可能先出現「?」（電池數據更新中），之後變成白色數字，提示文字是「xx.x W（電池實測）」
4. 圖示上的數字清楚、沒有被切掉、不會糊
5. 右鍵勾選「開機自動啟動」→ 結束程式 → 重新開機，確認圖示會自動出現
6. 右鍵「結束」後，圖示會消失

若顯卡在插電時顯示「讀不到」，回報給使用者：獨立顯卡休眠時 NVML 可能讀不到，需另外討論是否要改成顯示 0。

- [ ] **Step 7: 提交**：略過
