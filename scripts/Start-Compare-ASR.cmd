@echo off
chcp 65001 >nul
setlocal
set "app=%~dp0..\src\Egorik.App\bin\Release\net10.0-windows10.0.17763.0"
if not exist "%app%\Egorik.exe" goto build
if not exist "%app%\tinyasr.dll" goto build
tasklist /FI "IMAGENAME eq Egorik.exe" /NH | findstr /I /L "Egorik.exe" >nul
if not errorlevel 1 (
    echo Сначала полностью закрой Егорика через значок в трее и повтори запуск.
    pause
    exit /b 1
)
start "" "%app%\Egorik.exe" --compare-asr
exit /b 0
:build
echo Сначала выполни scripts\Build-TinyAsr.ps1 и dotnet build Egorik.slnx -c Release.
pause
exit /b 1
