$ErrorActionPreference = "Stop"
$root = if ($PSScriptRoot) { $PSScriptRoot } else { (Get-Location).Path }
$distDir = Join-Path $root "dist\V-engine-php-Ide"
$appDistDir = Join-Path $distDir "app"
$archivePath = Join-Path $root "dist\V-engine-php-Ide-win-x64.zip"

Write-Host "1. Остановка запущенного экземпляра IDE..." -ForegroundColor Cyan
Stop-Process -Name "MyPhpIde" -Force -ErrorAction SilentlyContinue

Write-Host "2. Подготовка релизной структуры..." -ForegroundColor Cyan
if (Test-Path $distDir) { Remove-Item $distDir -Recurse -Force }
if (Test-Path $archivePath) { Remove-Item $archivePath -Force }
New-Item -ItemType Directory -Force -Path $appDistDir, "$distDir\logs", "$distDir\projects", "$distDir\runtime" | Out-Null

Write-Host "3. Публикация portable Release-сборки..." -ForegroundColor Cyan
dotnet publish (Join-Path $root "src\MyPhpIde.UI\MyPhpIde.UI.csproj") `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=false `
    -p:IncludeNativeLibrariesForSelfExtract=false `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -p:SatelliteResourceLanguages=en\;ru `
    -o $appDistDir

if ($LASTEXITCODE -ne 0) { throw "Release publish failed." }

Get-ChildItem -Path $appDistDir -Filter "*.xml" -Recurse -ErrorAction SilentlyContinue |
    Remove-Item -Force -ErrorAction SilentlyContinue

Write-Host "4. Копирование portable runtime..." -ForegroundColor Cyan
$sourceRuntime = Join-Path $root "runtime"
$targetRuntime = Join-Path $distDir "runtime"
if (Test-Path $sourceRuntime) {
    robocopy $sourceRuntime $targetRuntime /E `
        /XD temp data conf\generated webview2 `
        /XF *.log ide-settings.json `
        /NFL /NDL /NJH /NJS /NP | Out-Null
}

$requiredFiles = @("MyPhpIde.exe", "MyPhpIde.Core.dll", "MyPhpIde.Infrastructure.dll")
foreach ($requiredFile in $requiredFiles) {
    if (-not (Test-Path (Join-Path $appDistDir $requiredFile))) {
        throw "Missing build artifact: $requiredFile"
    }
}

$launcher = "@echo off`r`nstart `"`" `"%~dp0app\MyPhpIde.exe`"`r`n"
Set-Content -Path (Join-Path $distDir "Запустить V-engine php-Ide.bat") -Value $launcher -Encoding ASCII

Write-Host "5. Создание ZIP-архива..." -ForegroundColor Cyan
Compress-Archive -Path (Join-Path $distDir "*") -DestinationPath $archivePath -CompressionLevel Optimal

Write-Host "" 
Write-Host "Release build complete." -ForegroundColor Green
Write-Host "EXE: $appDistDir\MyPhpIde.exe" -ForegroundColor Yellow
Write-Host "Package: $archivePath" -ForegroundColor Yellow

