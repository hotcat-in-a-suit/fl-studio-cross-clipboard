@echo off
chcp 65001 >nul
title FL Cross Clipboard - Desinstalar
rem Se copia a si mismo a TEMP para poder borrar la carpeta donde esta instalado.
if /i not "%~1"=="/fromtemp" (
    copy /y "%~f0" "%TEMP%\FLCrossClipboard_uninstall.bat" >nul
    start "" "%TEMP%\FLCrossClipboard_uninstall.bat" /fromtemp
    exit /b 0
)
taskkill /IM FLCrossClipboard.exe /F >nul 2>&1
ping -n 2 127.0.0.1 >nul
for /f "usebackq delims=" %%D in (`powershell -NoProfile -Command "[Environment]::GetFolderPath('MyDocuments')"`) do set "DOCS=%%D"
for /f "usebackq delims=" %%S in (`powershell -NoProfile -Command "[Environment]::GetFolderPath('Startup')"`) do set "STARTUP=%%S"
del /q "%STARTUP%\FL Cross Clipboard.lnk" >nul 2>&1
del /q "%DOCS%\Image-Line\FL Studio\Settings\Piano roll scripts\FL Cross Clipboard.pyscript" >nul 2>&1
reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\FLCrossClipboard" /f >nul 2>&1
rd /s /q "%LOCALAPPDATA%\FLCrossClipboard" >nul 2>&1
rd /s /q "%APPDATA%\FLCrossClipboard" >nul 2>&1
echo FL Cross Clipboard desinstalado.
pause
(goto) 2>nul & del "%~f0"
