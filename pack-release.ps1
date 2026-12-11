$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$snowCs = Join-Path $root 'SnowLyrics.cs'
if (-not (Test-Path $snowCs)) {
    throw "未找到源码文件: $snowCs"
}

$srcText = Get-Content -Path $snowCs -Raw -Encoding UTF8
$verMatch = [regex]::Match($srcText, 'AppVersion\s*=\s*"([0-9]+(?:\.[0-9]+)+)"')
if (-not $verMatch.Success) {
    throw "未能从 SnowLyrics.cs 提取 AppVersion"
}
$appVer = $verMatch.Groups[1].Value

$distDir = Join-Path $root 'dist'
$stageDir = Join-Path $distDir '_stage'
$zipName = "SnowLyrics-v$appVer-win64.zip"
$zipPath = Join-Path $distDir $zipName
$versionJsonPath = Join-Path $distDir 'version.json'

# 1. Rebuild SnowLyrics.exe via build.ps1
$buildScript = Join-Path $root 'build.ps1'
powershell -ExecutionPolicy Bypass -File $buildScript
if ($LASTEXITCODE -ne 0) {
    throw "Build failed with exit code $LASTEXITCODE"
}

# 2. Prepare clean portable staging directory inside E:\...\dist\_stage
if (Test-Path $stageDir) {
    Remove-Item -Path $stageDir -Recurse -Force
}
if (-not (Test-Path $distDir)) {
    New-Item -ItemType Directory -Path $distDir -Force | Out-Null
}
New-Item -ItemType Directory -Path $stageDir -Force | Out-Null

$rootFiles = @('SnowLyrics.exe', 'SnowLyrics-wings.ico', 'README.md')
foreach ($f in $rootFiles) {
    $src = Join-Path $root $f
    if (Test-Path $src) {
        Copy-Item -Path $src -Destination (Join-Path $stageDir $f) -Force
    }
}

$copyDirs = @('lib', 'themes', 'presets', 'folia-mod')
foreach ($d in $copyDirs) {
    $srcDir = Join-Path $root $d
    if (Test-Path $srcDir) {
        $dstDir = Join-Path $stageDir $d
        Copy-Item -Path $srcDir -Destination $dstDir -Recurse -Force
        Get-ChildItem -Path $dstDir -Recurse -Include '*.tmp', '*.log' -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue
    }
}

$stagedCount = @(Get-ChildItem -Path $stageDir -Recurse -File).Count

if (Test-Path $zipPath) {
    Remove-Item -Path $zipPath -Force
}
Compress-Archive -Path (Join-Path $stageDir '*') -DestinationPath $zipPath -CompressionLevel Optimal

Remove-Item -Path $stageDir -Recurse -Force

$zipInfo = Get-Item $zipPath
$sizeMbExact = $zipInfo.Length / 1MB
$sizeMb = [Math]::Round($sizeMbExact, 2)
$sizeText = ("{0:0.0} MB" -f $sizeMbExact)
$sha256 = (Get-FileHash -Path $zipPath -Algorithm SHA256).Hash.ToLowerInvariant()
$todayStr = (Get-Date).ToString('yyyy-MM-dd')

$manifestObj = [ordered]@{
    version     = $appVer
    date        = $todayStr
    sizeBytes   = $zipInfo.Length
    sizeText    = $sizeText
    sha256      = $sha256
    downloadUrl = 'https://xz.saisqi.xyz/files/SnowLyrics-win-x64.zip'
    releaseUrl  = "https://github.com/ruik-lok/SnowLyrics/releases/tag/v$appVer"
    changelog   = @(
        '新增竖排诗词模式（writing-mode: vertical-rl）与纵向卡拉 OK 扫光，搭配青绿竖排诗词精品预设',
        '新增动态迷你专辑封面与旋转黑胶唱片角标（支持 Stage API 与 SMTC 双通道实时封面）',
        '新增 24 柱极简流光频谱细条及黑胶频谱流光预设，扩充至 10 套场景预设'
    )
}
$manifestJson = $manifestObj | ConvertTo-Json -Depth 4
$utf8NoBom = New-Object System.Text.UTF8Encoding($false)
[System.IO.File]::WriteAllText($versionJsonPath, $manifestJson, $utf8NoBom)

Write-Output ("RELEASE_VERSION=" + $appVer)
Write-Output ("RELEASE_ZIP=" + $zipInfo.FullName)
Write-Output ("ZIP_SIZE_MB=" + $sizeMb)
Write-Output ("ZIP_SHA256=" + $sha256)
Write-Output ("VERSION_JSON=" + $versionJsonPath)
Write-Output ("FILE_COUNT=" + $stagedCount)
