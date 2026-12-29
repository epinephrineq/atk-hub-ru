$ErrorActionPreference = "Stop"

$null = & "$env:SystemRoot\System32\chcp.com" 65001
[Console]::InputEncoding = [System.Text.Encoding]::UTF8
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$OutputEncoding = [System.Text.Encoding]::UTF8

$expectedAsar = 88
$expectedApp = 33
$envTag = "${expectedAsar}:${expectedApp}"

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Start-Process powershell -Verb RunAs -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`""
    exit
}

$atkDir = "C:\Program Files\ATK HUB"
$envFile = Join-Path $atkDir "resources\app-env.json"
$mainDir = Join-Path $atkDir "resources\main"
$mainAsar = Join-Path $mainDir "app.asar"
$mainBak = Join-Path $mainDir "app.asar.bak"
$mainBakMeta = Join-Path $mainDir "app.asar.bak.meta"
$shellAsar = Join-Path $atkDir "resources\app.asar"
$shellBak = Join-Path $atkDir "resources\app.asar.bak"
$shellBakMeta = Join-Path $atkDir "resources\app.asar.bak.meta"
$patchedMain = Join-Path $PSScriptRoot "app.asar"
$patchedShell = Join-Path $PSScriptRoot "app_shell.asar"

if (-not (Test-Path $patchedMain)) {
    Write-Error "Не найден файл патча: $patchedMain"
}

if (Test-Path $envFile) {
    $envJson = Get-Content $envFile -Raw -Encoding UTF8 | ConvertFrom-Json
    if ($envJson.CUR_ASAR_VERSION -ne $expectedAsar -or $envJson.APP_VERSION -ne $expectedApp) {
        Write-Host "Версия ATK HUB (ASAR v$($envJson.CUR_ASAR_VERSION) / App v$($envJson.APP_VERSION)) не совпадает с патчем (ASAR v$expectedAsar / App v$expectedApp)." -ForegroundColor Red
        Read-Host "Установка отменена. Нажмите Enter для выхода"
        exit 1
    }
}

Write-Host "Останавливаем ATK HUB..." -ForegroundColor Cyan
Get-Process -Name "ATK HUB" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 800

$savedMainTag = if (Test-Path $mainBakMeta) { (Get-Content $mainBakMeta -Raw -Encoding UTF8).Trim() } else { $null }
if (-not (Test-Path $mainBak) -or $savedMainTag -ne $envTag) {
    Write-Host "Создаём/обновляем резервную копию: $mainBak" -ForegroundColor Yellow
    Copy-Item -Path $mainAsar -Destination $mainBak -Force
    [System.IO.File]::WriteAllText($mainBakMeta, $envTag, [System.Text.UTF8Encoding]::new($false))
}

Write-Host "Устанавливаем русификацию основного интерфейса (ASAR v$expectedAsar / App v$expectedApp)..." -ForegroundColor Cyan
Copy-Item -Path $patchedMain -Destination $mainAsar -Force

if (Test-Path $patchedShell) {
    $savedShellTag = if (Test-Path $shellBakMeta) { (Get-Content $shellBakMeta -Raw -Encoding UTF8).Trim() } else { $null }
    if (-not (Test-Path $shellBak) -or $savedShellTag -ne $envTag) {
        Write-Host "Создаём/обновляем резервную копию оболочки (трей): $shellBak" -ForegroundColor Yellow
        Copy-Item -Path $shellAsar -Destination $shellBak -Force
        [System.IO.File]::WriteAllText($shellBakMeta, $envTag, [System.Text.UTF8Encoding]::new($false))
    }
    Write-Host "Устанавливаем перевод трея и уведомлений..." -ForegroundColor Cyan
    Copy-Item -Path $patchedShell -Destination $shellAsar -Force
}

Write-Host "Готово! Запускаем ATK HUB..." -ForegroundColor Green
$exe = Join-Path $atkDir "ATK HUB.exe"
if (Test-Path $exe) {
    Start-Process -FilePath "explorer.exe" -ArgumentList "`"$exe`""
}
Read-Host "Нажмите Enter, чтобы закрыть окно"
