@echo off
setlocal

REM One-click installer for NumberingPlugin (no admin rights required).
REM
REM Usage:
REM   install.cmd                 -> build & install for Revit 2024
REM   install.cmd 2021            -> build & install for Revit 2021
REM   install.cmd All             -> build & install for Revit 2021-2025
REM   install.cmd 2024 -SkipBuild -> reinstall without rebuilding
REM   install.cmd 2024 -Uninstall -> remove the plugin for Revit 2024
REM   install.cmd 2024 -Force     -> ignore the "Revit is running" check

powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0scripts\install-addin.ps1" %*

set CODE=%ERRORLEVEL%
echo.
if %CODE% neq 0 (
    echo [FAILED] Installation finished with error code %CODE%. See messages above.
) else (
    echo [OK] Done. Restart Revit and open the "Add-Ins" tab -^> "Нумерация" -^> "Нумерация элементов".
)
pause
endlocal
exit /b %CODE%
