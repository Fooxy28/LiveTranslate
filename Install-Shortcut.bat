@echo off
setlocal
set "APP_DIR=%~dp0dist"
set "EXE_PATH=%APP_DIR%\LiveTranslate.exe"

if not exist "%EXE_PATH%" (
    echo File LiveTranslate.exe belum ditemukan di %APP_DIR%.
    pause
    exit /b 1
)

powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$ws = New-Object -ComObject WScript.Shell; " ^
  "$desktop = [Environment]::GetFolderPath('Desktop'); " ^
  "$startMenu = Join-Path ([Environment]::GetFolderPath('Programs')) 'Live Translate.lnk'; " ^
  "$sc1 = $ws.CreateShortcut((Join-Path $desktop 'Live Translate.lnk')); " ^
  "$sc1.TargetPath = '%EXE_PATH%'; $sc1.WorkingDirectory = '%APP_DIR%'; $sc1.Save(); " ^
  "$sc2 = $ws.CreateShortcut($startMenu); " ^
  "$sc2.TargetPath = '%EXE_PATH%'; $sc2.WorkingDirectory = '%APP_DIR%'; $sc2.Save();"

echo.
echo Berhasil! Shortcut 'Live Translate' sudah ditambahkan ke Desktop dan Start Menu.
echo Kamu sekarang bisa membukanya dari Desktop atau tekan tombol Windows lalu ketik "Live Translate".
pause
