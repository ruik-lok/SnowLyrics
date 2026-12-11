$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent $MyInvocation.MyCommand.Path
$distDir = Join-Path $root 'dist'
$stageDir = Join-Path $distDir '_stage'
$zipPath = Join-Path $distDir 'SnowLyrics-v8.0-win64.zip'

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
$sizeMb = [Math]::Round($zipInfo.Length / 1MB, 2)
Write-Output ("RELEASE_ZIP=" + $zipInfo.FullName)
Write-Output ("ZIP_SIZE_MB=" + $sizeMb)
Write-Output ("FILE_COUNT=" + $stagedCount)
