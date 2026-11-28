$ErrorActionPreference = "Stop"
$root = "h:\Server\OSPanel\home\PhpIde"
$distDir = "$root\dist\V-engine-php-Ide"

Write-Host "1. Остановка запущенных экземпляров IDE..." -ForegroundColor Cyan
Stop-Process -Name "MyPhpIde" -Force -ErrorAction SilentlyContinue

Write-Host "2. Подготовка директории дистрибутива: $distDir" -ForegroundColor Cyan
if (Test-Path $distDir) { Remove-Item $distDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $distDir | Out-Null

Write-Host "3. Публикация Release-сборки (win-x64)..." -ForegroundColor Cyan
dotnet publish "$root\src\MyPhpIde.UI\MyPhpIde.UI.csproj" `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=true `
    -p:IncludeNativeLibrariesForSelfExtract=true `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o "$distDir"

Write-Host "4. Копирование portable-окружения runtime/..." -ForegroundColor Cyan
New-Item -ItemType Directory -Force -Path "$distDir\logs", "$distDir\projects", "$distDir\runtime" | Out-Null

if (Test-Path "$root\runtime") {
    robocopy "$root\runtime" "$distDir\runtime" /E /XD temp data /NFL /NDL /NJH /NJS | Out-Null
}

Write-Host "
=== Релизная сборка V-engine:php-Ide успешно завершена! ===" -ForegroundColor Green
Write-Host "Готовый portable-дистрибутив находится в: $distDir" -ForegroundColor Yellow
