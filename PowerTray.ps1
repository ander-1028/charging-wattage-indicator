param([switch]$Test)
$ErrorActionPreference = 'Stop'

# Smart App Control 會擋未簽章的 exe，所以改在 PowerShell 裡即時編譯 C# 並執行
[string[]]$files = Get-ChildItem (Join-Path $PSScriptRoot 'src') -Filter *.cs | ForEach-Object { $_.FullName }
if ($Test) { $files += Join-Path $PSScriptRoot 'tests\SelfTest.cs' }

$cp = New-Object System.CodeDom.Compiler.CompilerParameters
$cp.GenerateInMemory = $true
$cp.CompilerOptions = '/codepage:65001'  # 原始碼是無 BOM 的 UTF-8
[void]$cp.ReferencedAssemblies.AddRange([string[]]@('System.dll', 'System.Drawing.dll', 'System.Windows.Forms.dll', 'System.Management.dll'))
Add-Type -Path $files -CompilerParameters $cp

if ($Test) { exit ([SelfTest]::Main()) }
[PowerTray.Program]::Run($PSCommandPath)