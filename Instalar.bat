@echo off
chcp 65001 >nul
setlocal EnableExtensions
title FL Cross Clipboard - Instalador
cd /d "%~dp0"

echo ==========================================================
echo   FL Cross Clipboard  -  Ctrl+C / Ctrl+V entre proyectos
echo   para el Piano Roll de FL Studio (Windows, 64 bits)
echo ==========================================================
echo.

set "SRC=%~dp0src"
if not exist "%SRC%\FLCrossClipboard.cs" (
    echo [ERROR] No encuentro la carpeta "src" junto a este .bat.
    echo         Descomprime el .zip completo antes de ejecutar el instalador.
    goto :fail
)

rem --- Windows de 64 bits ---
if /i not "%PROCESSOR_ARCHITECTURE%"=="AMD64" if /i not "%PROCESSOR_ARCHITEW6432%"=="AMD64" if /i not "%PROCESSOR_ARCHITECTURE%"=="ARM64" (
    echo [ERROR] Se necesita Windows de 64 bits ^(FL Studio 64 bits^).
    goto :fail
)

rem --- Compilador de C# incluido en Windows (.NET Framework 4) ---
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
    echo [ERROR] No encontre el compilador de .NET Framework 4 que trae Windows.
    echo         Activa ".NET Framework 4.8" en "Activar o desactivar caracteristicas de Windows".
    goto :fail
)

set "APPDIR=%LOCALAPPDATA%\FLCrossClipboard"
set "EXE=%APPDIR%\FLCrossClipboard.exe"

echo [1/5] Cerrando version anterior (si estaba abierta)...
taskkill /IM FLCrossClipboard.exe /F >nul 2>&1
ping -n 2 127.0.0.1 >nul

echo [2/5] Compilando el programa...
if not exist "%APPDIR%" mkdir "%APPDIR%"
"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ /out:"%EXE%" /r:System.Windows.Forms.dll /r:System.Drawing.dll "%SRC%\FLCrossClipboard.cs"
if errorlevel 1 (
    echo [ERROR] Fallo la compilacion.
    goto :fail
)
copy /y "%~dp0Desinstalar.bat" "%APPDIR%\Desinstalar.bat" >nul

echo [3/5] Limpiando restos de versiones anteriores...
for /f "usebackq delims=" %%D in (`powershell -NoProfile -Command "[Environment]::GetFolderPath('MyDocuments')"`) do set "DOCS=%%D"
if defined DOCS (
    del /q "%DOCS%\Image-Line\FL Studio\Settings\Piano roll scripts\FL Cross Clipboard.pyscript" >nul 2>&1
    if exist "%DOCS%\Image-Line\FL Studio\Settings\Piano roll scripts\Entre proyectos" rd /s /q "%DOCS%\Image-Line\FL Studio\Settings\Piano roll scripts\Entre proyectos" >nul 2>&1
)
del /q "%APPDIR%\template.pyscript" "%APPDIR%\scriptdir.txt" >nul 2>&1
del /q "%APPDATA%\FLCrossClipboard\debug.on" "%APPDATA%\FLCrossClipboard\test.injected" "%APPDATA%\FLCrossClipboard\clipboard.txt" "%APPDATA%\FLCrossClipboard\clipboard.json" >nul 2>&1

echo [4/5] Inicio automatico con Windows...
rem La ruta va por variable de entorno para que funcione con cualquier nombre de usuario.
powershell -NoProfile -Command "$s=(New-Object -ComObject WScript.Shell).CreateShortcut([Environment]::GetFolderPath('Startup')+'\FL Cross Clipboard.lnk'); $s.TargetPath=$env:EXE; $s.WorkingDirectory=$env:APPDIR; $s.Description='FL Cross Clipboard'; $s.Save()"
if errorlevel 1 echo [AVISO] No se pudo crear el acceso de inicio automatico.

echo [5/5] Registrando en "Aplicaciones instaladas" y arrancando...
set "UNKEY=HKCU\Software\Microsoft\Windows\CurrentVersion\Uninstall\FLCrossClipboard"
reg add "%UNKEY%" /v DisplayName /t REG_SZ /d "FL Cross Clipboard" /f >nul
reg add "%UNKEY%" /v DisplayVersion /t REG_SZ /d "4.0" /f >nul
reg add "%UNKEY%" /v Publisher /t REG_SZ /d "FL Cross Clipboard (open source)" /f >nul
reg add "%UNKEY%" /v DisplayIcon /t REG_SZ /d "%EXE%" /f >nul
reg add "%UNKEY%" /v InstallLocation /t REG_SZ /d "%APPDIR%" /f >nul
reg add "%UNKEY%" /v UninstallString /t REG_SZ /d "\"%APPDIR%\Desinstalar.bat\"" /f >nul
reg add "%UNKEY%" /v NoModify /t REG_DWORD /d 1 /f >nul
reg add "%UNKEY%" /v NoRepair /t REG_DWORD /d 1 /f >nul
start "" "%EXE%"

echo.
echo ==========================================================
echo   LISTO. Funciona en segundo plano (icono junto al reloj)
echo   y arranca solo cada vez que enciendas el PC.
echo ==========================================================
echo.
echo   Ctrl+C en el Piano Roll de un proyecto,
echo   Ctrl+V en el Piano Roll de otra ventana de FL Studio.
echo.
echo   Para desinstalar: Configuracion ^> Aplicaciones ^> FL Cross Clipboard
echo   (o ejecuta Desinstalar.bat).
echo.
pause
exit /b 0

:fail
echo.
pause
exit /b 1
