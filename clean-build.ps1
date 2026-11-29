$ErrorActionPreference = "Stop"
$root = if ($PSScriptRoot) { $PSScriptRoot } else { (Get-Location).Path }
$distDir = Join-Path $root "dist\V-engine-php-Ide"
$appDistDir = Join-Path $distDir "app"

Write-Host "1. Остановка запущенных процессов IDE и серверов..." -ForegroundColor Cyan
foreach ($proc in @("MyPhpIde", "httpd", "mysqld")) {
    Stop-Process -Name $proc -Force -ErrorAction SilentlyContinue
}
Start-Sleep -Milliseconds 500

Write-Host "2. Полная очистка старых данных, кэшей сборки и временных файлов..." -ForegroundColor Cyan
$cleanTargets = @(
    (Join-Path $root "dist"),
    (Join-Path $root "app"),
    (Join-Path $root "logs"),
    (Join-Path $root "runtime\temp"),
    (Join-Path $root "runtime\conf\generated"),
    (Join-Path $root "src\MyPhpIde.Core\bin"),
    (Join-Path $root "src\MyPhpIde.Core\obj"),
    (Join-Path $root "src\MyPhpIde.Infrastructure\bin"),
    (Join-Path $root "src\MyPhpIde.Infrastructure\obj"),
    (Join-Path $root "src\MyPhpIde.UI\bin"),
    (Join-Path $root "src\MyPhpIde.UI\obj")
)

foreach ($target in $cleanTargets) {
    if (Test-Path $target) {
        Remove-Item -Path $target -Recurse -Force -ErrorAction SilentlyContinue
        Write-Host "   Удалено: $target" -ForegroundColor DarkGray
    }
}

Write-Host "3. Очистка кэша NuGet и сборка с нуля (Release x64)..." -ForegroundColor Cyan
dotnet clean "$root\src\MyPhpIde.slnx" -c Release -v quiet
New-Item -ItemType Directory -Force -Path $appDistDir, "$distDir\logs", "$distDir\projects", "$distDir\runtime" | Out-Null

dotnet publish "$root\src\MyPhpIde.UI\MyPhpIde.UI.csproj" -c Release -r win-x64 --self-contained true -p:PublishSingleFile=false -p:DebugType=None -p:DebugSymbols=false -p:PublishDir="$appDistDir\"

if ($LASTEXITCODE -ne 0) { throw "Ошибка при публикации Release-сборки!" }

# Удаляем XML-файлы документации библиотек для уменьшения размера дистрибутива
Get-ChildItem -Path $appDistDir -Filter "*.xml" -Recurse | Remove-Item -Force -ErrorAction SilentlyContinue

Write-Host "4. Копирование чистого portable-окружения runtime/ (без старых БД и кэшей)..." -ForegroundColor Cyan
if (Test-Path "$root\runtime") {
    robocopy "$root\runtime" "$distDir\runtime" /E /XD "$root\runtime\temp" "$root\runtime\mariadb\data" "$root\runtime\conf\generated" webview2 /XF *.log ide-settings.json /NFL /NDL /NJH /NJS | Out-Null
}

$launcher = "@echo off`r`nstart `"`" `"%~dp0app\MyPhpIde.exe`"`r`n"
Set-Content -Path "$distDir\Запустить V-engine php-Ide.bat" -Value $launcher -Encoding Default

Write-Host "`n=== Чистовая сборка успешно завершена! ===" -ForegroundColor Green
Write-Host "Дистрибутив готов: $distDir" -ForegroundColor Yellow



