$ErrorActionPreference = "Stop"

$dir = Split-Path -Parent $MyInvocation.MyCommand.Path
$csc = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
$wpf = "C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF"

if (-not (Test-Path $csc)) {
    throw "未找到 .NET Framework 4.8 编译器: $csc"
}

$winmd = @()
if (Test-Path "C:\Windows\System32\WinMetadata\Windows.Media.winmd") {
    $winmd = @(
        "/r:C:\Windows\System32\WinMetadata\Windows.Media.winmd",
        "/r:C:\Windows\System32\WinMetadata\Windows.Foundation.winmd",
        "/r:C:\Windows\System32\WinMetadata\Windows.Storage.winmd"
    )
} else {
    $um = "C:\Program Files (x86)\Windows Kits\10\UnionMetadata"
    $found = Get-ChildItem $um -Recurse -Filter "Windows.winmd" -ErrorAction SilentlyContinue | Select-Object -First 1
    if ($found) { $winmd = @("/r:$($found.FullName)") }
}

$icon = Join-Path $dir "SnowLyrics-wings.ico"
if (-not (Test-Path $icon)) { $icon = Join-Path $dir "SnowLyrics.ico" }

$coreFiles = @(Get-ChildItem (Join-Path $dir "Core") -Filter "*.cs" -ErrorAction SilentlyContinue | Sort-Object Name | ForEach-Object { $_.FullName })
$uiFiles = @(Get-ChildItem (Join-Path $dir "UI") -Filter "*.cs" -ErrorAction SilentlyContinue | Sort-Object Name | ForEach-Object { $_.FullName })

Write-Host "正在编译 SnowLyrics.exe ..."
& $csc /nologo /target:winexe /out:"$dir\SnowLyrics.exe" /win32icon:"$icon" /utf8output `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll `
    /r:System.Runtime.Serialization.dll /r:System.Web.Extensions.dll /r:System.Net.Http.dll `
    /r:System.IO.Compression.dll /r:System.IO.Compression.FileSystem.dll `
    /r:System.Xml.dll /r:System.Xaml.dll `
    /r:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\System.Runtime.dll `
    /r:C:\Windows\Microsoft.NET\Framework64\v4.0.30319\System.Runtime.InteropServices.WindowsRuntime.dll `
    /r:"$wpf\PresentationCore.dll" /r:"$wpf\PresentationFramework.dll" /r:"$wpf\WindowsBase.dll" `
    /r:"$wpf\WindowsFormsIntegration.dll" /r:"$wpf\UIAutomationClient.dll" /r:"$wpf\UIAutomationTypes.dll" `
    /r:"$dir\lib\Microsoft.Web.WebView2.Core.dll" /r:"$dir\lib\Microsoft.Web.WebView2.Wpf.dll" `
    $winmd `
    "$dir\SnowLyrics.cs" `
    $coreFiles `
    $uiFiles

if ($LASTEXITCODE -ne 0) {
    throw "编译失败，退出码: $LASTEXITCODE"
}
Write-Host "编译成功: $(Join-Path $dir 'SnowLyrics.exe')"
