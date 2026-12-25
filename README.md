# Charging Wattage Indicator

A small Windows tray icon that shows how many watts your laptop is using right now. No admin rights, no dependencies, no network access. The menus are in Traditional Chinese.

在 Windows 右下角通知區顯示筆電目前耗電瓦數的小工具。

## 安裝 / Install

1. 按這個頁面上方的 **Code → Download ZIP** 下載
2. 解壓縮**之前**，在 ZIP 檔上按右鍵 →「內容」→ 勾選「解除封鎖」→「確定」（從網路下載的指令檔，Windows 可能會擋）
3. 解壓縮，雙擊 `install.cmd`

*Download the ZIP, right-click it → Properties → Unblock, extract it, then double-click `install.cmd`.*

程式會裝到 `%LOCALAPPDATA%\ChargingWattageIndicator`，並在開始功能表加上「Charging Wattage Indicator」。裝好後解壓縮的資料夾可以刪掉。圖示一開始可能收在工作列的「^」裡，拖出來就會一直顯示。

- **開機自動啟動**：點一下圖示，勾選「開機自動啟動」（預設關閉）
- **結束**：點一下圖示 →「結束」
- **更新**：下載新版，再執行一次 `install.cmd`
- **解除安裝**：執行 `uninstall.cmd`，會一併移除程式、捷徑和開機啟動設定

不想安裝的話，直接雙擊 `start.cmd` 就能執行。

## 它顯示什麼

- **用電池時**：白色數字，是 Windows 回報的電池放電功率（整機實測），細項另外顯示剩餘使用時間
- **插電時**：橘黃色數字，是插座端的估計值 = (CPU + 獨立顯卡 + 其他零件 15 W + 充電功率) ÷ 變壓器效率 0.87
- **插著電但電量在下降時**（例如用功率不夠的 USB-C 充電器）：Windows 仍會說「充電中」。程式偵測到剩餘電量在下降，就改用白色顯示電池放電量，並標示「充電器供電不足，電池放電中」
- 滑鼠停在圖示上，或點一下，可以看到細項

## 需求

- Windows 10 / 11 筆電（需要有電池）
- Windows PowerShell 5.1 與 .NET Framework 4.x（Windows 內建）
- 插電時的 CPU 功率需要 Windows 的 `Energy Meter` 效能計數器；讀不到時該項當作 0
- NVIDIA 顯卡（選用；沒有的話顯卡那一項顯示「讀不到」）

只在一台電腦上測試過：ASUS ROG Strix G16 G615JMR，Windows 11。

## 估計值要依機器調整

插電時的兩個常數是依上面那台電腦和它的 280 W 變壓器推估的，用在其他電腦上可能不準，可以在 `src/Power.cs` 開頭修改，再執行一次 `install.cmd`：

- `OtherW = 15.0`：螢幕、記憶體、SSD、風扇等其他零件
- `AdapterEfficiency = 0.87`：變壓器效率

## 為什麼用 PowerShell 執行，而不是 exe

Windows 的 Smart App Control 會擋下沒有數位簽章的 exe。所以這個工具不編成 exe，而是由 `PowerTray.ps1` 在執行時用 PowerShell 內建的 `Add-Type` 編譯 `src/` 裡的 C# 程式碼。因此工作管理員裡會顯示成 `powershell.exe`。

`-ExecutionPolicy Bypass` 只對這個程式的腳本生效，不會改變系統的執行原則。安裝前歡迎先看過程式碼。

## 它會做什麼、不會做什麼

- 不連網路，不傳送任何資料
- 只有在你勾選「開機自動啟動」時，才會寫入 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run` 的 `PowerTray` 值；取消勾選就刪除
- `monitor.ps1` 是另外的耗電記錄工具，不會被安裝，要自己執行。它會把讀數和當下最耗 CPU 的程式名稱寫到 `logs/`，這些記錄含有個人使用作息，已經用 `.gitignore` 排除

## 開發

執行自我測試：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\PowerTray.ps1 -Test
```

- 設計文件：`docs/superpowers/specs/2026-12-19-power-tray-design.md`
- 最初的實作計畫：`docs/superpowers/plans/2026-12-19-power-tray.md`（後來改用 PowerShell 執行，以設計文件為準）
