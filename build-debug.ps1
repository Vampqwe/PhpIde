$ErrorActionPreference = "Stop"
$root = if ($PSScriptRoot) { $PSScriptRoot } else { (Get-Location).Path }

Write-Host "Fast Debug build: win-x64" -ForegroundColor Cyan

dotnet restore (Join-Path $root "src\MyPhpIde.slnx")
if ($LASTEXITCODE -ne 0) { throw "Restore failed." }

dotnet build (Join-Path $root "src\MyPhpIde.slnx") `
    -c Debug `
    -p:Platform=x64 `
    -p:DebugSymbols=true `
    -p:DebugType=portable `
    --no-restore

if ($LASTEXITCODE -ne 0) { throw "Debug build failed." }

Write-Host "" 
Write-Host "Debug build complete." -ForegroundColor Green
Write-Host "Executable: $root\app\MyPhpIde.exe" -ForegroundColor Yellow
