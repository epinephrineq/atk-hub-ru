$ErrorActionPreference = "Stop"

$null = & "$env:SystemRoot\System32\chcp.com" 65001
[Console]::InputEncoding = [System.Text.Encoding]::UTF8
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
$OutputEncoding = [System.Text.Encoding]::UTF8

$isAdmin = ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)
if (-not $isAdmin) {
    Start-Process powershell -Verb RunAs -ArgumentList "-NoProfile -ExecutionPolicy Bypass -File `"$PSCommandPath`""
    exit
}

$atkDir = "C:\Program Files\ATK HUB"
$envFile = Join-Path $atkDir "resources\app-env.json"
$mainAsar = Join-Path $atkDir "resources\main\app.asar"
$mainBak = Join-Path $mainAsar ".bak"
$mainBakMeta = Join-Path $mainAsar ".bak.meta"
$shellAsar = Join-Path $atkDir "resources\app.asar"
$shellBak = Join-Path $shellAsar ".bak"
$shellBakMeta = Join-Path $shellAsar ".bak.meta"
$mainBak = "${mainAsar}.bak"
$mainBakMeta = "${mainAsar}.bak.meta"
$shellBak = "${shellAsar}.bak"
$shellBakMeta = "${shellAsar}.bak.meta"

if (-not (Test-Path $mainBak) -and -not (Test-Path $shellBak)) {
    Write-Error "Резервные копии не найдены."
}

$hasEnv = Test-Path $envFile
$envTag = if ($hasEnv) {
    $envJson = Get-Content $envFile -Raw -Encoding UTF8 | ConvertFrom-Json
    "$($envJson.CUR_ASAR_VERSION):$($envJson.APP_VERSION)"
} else { $null }

if ($hasEnv -and (Test-Path $mainBakMeta)) {
    $savedTag = (Get-Content $mainBakMeta -Raw -Encoding UTF8).Trim()
    if ($savedTag -ne $envTag) {
        Write-Host "Резервная копия main\app.asar.bak ($savedTag) относится к другой версии ($envTag). Откат отменён." -ForegroundColor Red
        Read-Host "Нажмите Enter для выхода"
        exit 1
    }
}
if ($hasEnv -and (Test-Path $shellBakMeta)) {
    $savedTag = (Get-Content $shellBakMeta -Raw -Encoding UTF8).Trim()
    if ($savedTag -ne $envTag) {
        Write-Host "Резервная копия app.asar.bak ($savedTag) относится к другой версии ($envTag). Откат отменён." -ForegroundColor Red
        Read-Host "Нажмите Enter для выхода"
        exit 1
    }
}

Write-Host "Останавливаем ATK HUB..." -ForegroundColor Cyan
Get-Process -Name "ATK HUB" -ErrorAction SilentlyContinue | Stop-Process -Force -ErrorAction SilentlyContinue
Start-Sleep -Milliseconds 800

if (Test-Path $mainBak) {
    Write-Host "Восстанавливаем resources\main\app.asar..." -ForegroundColor Yellow
    Copy-Item -Path $mainBak -Destination $mainAsar -Force
}
if (Test-Path $shellBak) {
    Write-Host "Восстанавливаем resources\app.asar..." -ForegroundColor Yellow
    Copy-Item -Path $shellBak -Destination $shellAsar -Force
}

Write-Host "Оригинальная локализация восстановлена!" -ForegroundColor Green
$exe = Join-Path $atkDir "ATK HUB.exe"
if (Test-Path $exe) {
    Start-Process -FilePath "explorer.exe" -ArgumentList "`"$exe`""
}
Read-Host "Нажмите Enter, чтобы закрыть окно"
