param([switch]$Uninstall)
# Per-user install, no admin rights. Run through install.cmd / uninstall.cmd.
$ErrorActionPreference = 'Stop'
$dest = Join-Path $env:LOCALAPPDATA 'ChargingWattageIndicator'
$app = Join-Path $dest 'PowerTray.ps1'
$link = Join-Path ([Environment]::GetFolderPath('Programs')) 'Charging Wattage Indicator.lnk'
$launchArgs = "--headless powershell.exe -NoProfile -ExecutionPolicy Bypass -File `"$app`""

# Stop the installed copy, so an upgrade restarts with the new code
Get-CimInstance Win32_Process -Filter "Name='powershell.exe'" |
    Where-Object { $_.CommandLine -and $_.CommandLine.Contains("-File `"$app`"") } |
    ForEach-Object { Stop-Process -Id $_.ProcessId -Force }

if ($Uninstall) {
    # Only remove the startup entry if it points at the installed copy
    $run = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
    $value = (Get-ItemProperty $run -ErrorAction SilentlyContinue).PowerTray
    if ($value -and $value.Contains($app)) { Remove-ItemProperty $run -Name PowerTray }
    if (Test-Path $link) { Remove-Item $link }
    if (Test-Path $dest) { Remove-Item $dest -Recurse -Force }
    'Uninstalled.'
    exit 0
}

New-Item -ItemType Directory -Force $dest | Out-Null
Copy-Item (Join-Path $PSScriptRoot 'PowerTray.ps1') $dest -Force
Copy-Item (Join-Path $PSScriptRoot 'src') $dest -Recurse -Force

$s = (New-Object -ComObject WScript.Shell).CreateShortcut($link)
$s.TargetPath = Join-Path $env:SystemRoot 'System32\conhost.exe'
$s.Arguments = $launchArgs
$s.Save()

Start-Process conhost.exe -ArgumentList $launchArgs
"Installed to $dest"
'The wattage icon appears in the notification area in a few seconds (check the ^ menu).'
