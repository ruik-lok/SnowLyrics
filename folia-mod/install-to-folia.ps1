$ErrorActionPreference = 'Stop'

$sourceDir = Join-Path $PSScriptRoot 'snowlyrics-bridge'
$foliaRoot = 'D:\Folia\resources'
$targetRoot = Join-Path $foliaRoot 'mods'
$targetDir = Join-Path $targetRoot 'snowlyrics-bridge'

if (-not (Test-Path $foliaRoot)) {
    throw "未找到 Folia 资源目录：$foliaRoot"
}

if (-not (Test-Path $targetRoot)) {
    New-Item -ItemType Directory -Path $targetRoot -Force | Out-Null
}
if (-not (Test-Path $targetDir)) {
    New-Item -ItemType Directory -Path $targetDir -Force | Out-Null
}

$files = @('mod.json', 'index.cjs', 'client.mjs')
foreach ($f in $files) {
    $src = Join-Path $sourceDir $f
    $dst = Join-Path $targetDir $f
    if (-not (Test-Path $src)) {
        throw "缺少源文件：$src"
    }
    Copy-Item -Path $src -Destination $dst -Force
}

# Validate mod.json parses cleanly
$manifestPath = Join-Path $targetDir 'mod.json'
$manifest = Get-Content -Path $manifestPath -Raw -Encoding UTF8 | ConvertFrom-Json
Write-Output ("INSTALLED_MOD_ID=" + $manifest.id)
Write-Output ("INSTALLED_VERSION=" + $manifest.version)
Write-Output ("TARGET_DIR=" + $targetDir)
Get-ChildItem -Path $targetDir | Select-Object Name, Length, LastWriteTime | Format-Table -AutoSize
