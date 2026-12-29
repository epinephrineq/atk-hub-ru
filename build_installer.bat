@echo off
chcp 65001 >nul
python "%~dp0build_installer.py"
if errorlevel 1 (
    echo.
    echo Build failed!
    pause
    exit /b 1
)
echo.
pause
