$ErrorActionPreference = "Stop"
$root = "h:\Server\OSPanel\home\PhpIde"
$distDir = "$root\dist\V-engine-php-Ide"
$appDistDir = "$distDir\app"

Write-Host "1. Остановка запущенных экземпляров IDE..." -ForegroundColor Cyan
Stop-Process -Name "MyPhpIde" -Force -ErrorAction SilentlyContinue

Write-Host "2. Очистка и подготовка структуры дистрибутива: $distDir" -ForegroundColor Cyan
if (Test-Path $distDir) { Remove-Item $distDir -Recurse -Force }
New-Item -ItemType Directory -Force -Path $appDistDir, "$distDir\logs", "$distDir\projects", "$distDir\runtime" | Out-Null

Write-Host "3. Публикация Release-сборки в папку app\ (компактный EXE + DLL)..." -ForegroundColor Cyan
dotnet publish "$root\src\MyPhpIde.UI\MyPhpIde.UI.csproj" `
    -c Release `
    -r win-x64 `
    --self-contained true `
    -p:PublishSingleFile=false `
    -p:DebugType=None `
    -p:DebugSymbols=false `
    -o "$appDistDir"

# Удаляем XML-файлы комментариев IntelliSense из сборки для экономии места
Get-ChildItem -Path $appDistDir -Filter "*.xml" -Recurse | Remove-Item -Force -ErrorAction SilentlyContinue

Write-Host "4. Копирование portable-окружения runtime/..." -ForegroundColor Cyan
if (Test-Path "$root\runtime") {
    robocopy "$root\runtime" "$distDir\runtime" /E /XD temp data /NFL /NDL /NJH /NJS | Out-Null
}

# Создаём удобный скрипт запуска в корне дистрибутива
$launcher = "@echo off`r`nstart `"`" `"%~dp0app\MyPhpIde.exe`"`r`n"
Set-Content -Path "$distDir\Запустить V-engine php-Ide.bat" -Value $launcher -Encoding Default

Write-Host "`n=== Компактная релизная сборка успешно завершена! ===" -ForegroundColor Green
Write-Host "Исполняемый файл и DLL: $appDistDir\MyPhpIde.exe" -ForegroundColor Yellow
