@echo off
setlocal
cd /d "%~dp0"

where dotnet >nul 2>nul
if %errorlevel% neq 0 (
  echo [!] .NET SDK was not found in PATH.
  echo.
  echo     Just want to USE PulseBar on this PC? You do NOT need the .NET SDK.
  echo     Download the Portable Standalone ZIP ^(PulseBar-win-x64-Portable.zip^) from
  echo     GitHub Releases, extract it, and run PulseBar.exe directly.
  echo.
  echo     Only building from source requires the .NET 10 LTS SDK ^(or newer^):
  echo     https://dotnet.microsoft.com/download
  pause
  exit /b 1
)

set "SDK_MAJOR="
for /f "tokens=1 delims=." %%v in ('dotnet --version 2^>nul') do if not defined SDK_MAJOR set "SDK_MAJOR=%%v"
set "SDK_NUM="
for /f "delims=0123456789" %%x in ("%SDK_MAJOR%") do set "SDK_NUM=bad"
if not defined SDK_MAJOR set "SDK_NUM=bad"
if defined SDK_NUM (
  echo [!] Could not read .NET SDK version ^(got "%SDK_MAJOR%"^).
  pause
  exit /b 1
)
if %SDK_MAJOR% lss 10 (
  echo [!] Building from source requires .NET 10 LTS SDK or newer ^(.NET 8/9 reached End of Support Nov 10, 2026^). Detected .NET %SDK_MAJOR%.
  echo     Tip: To run PulseBar with NO .NET install, download the Portable Standalone ZIP from GitHub Releases.
  echo     Download .NET 10 LTS SDK from: https://dotnet.microsoft.com/download
  pause
  exit /b 1
)

set "TFM=net%SDK_MAJOR%.0-windows10.0.19041.0"
echo [*] Detected .NET SDK v%SDK_MAJOR% - building PulseBar (%TFM%)...

taskkill /IM PulseBar.exe >nul 2>nul
timeout /t 1 /nobreak >nul
tasklist /FI "IMAGENAME eq PulseBar.exe" | find /I "PulseBar.exe" >nul && taskkill /IM PulseBar.exe /F >nul 2>nul
set "DIAG_FLAG="
set "DIAG_LOG=%LOCALAPPDATA%\PulseBar\pulsebar-diag.log"
if /I "%~1"=="--diag" (
  set "DIAG_FLAG=--diag"
  if exist "%DIAG_LOG%" del /f /q "%DIAG_LOG%" >nul 2>nul
  if exist "pulsebar-diag.log" del /f /q "pulsebar-diag.log" >nul 2>nul
)

dotnet restore "src\PulseBar.csproj" -p:PulseBarTfm=%TFM% --disable-build-servers
if %errorlevel% neq 0 (
  if exist "src\obj\project.assets.json" (
    echo [!] Online NuGet restore failed. Attempting offline build with cached packages...
  ) else (
    echo.
    echo [!] NuGet restore failed. Check your internet connection or .NET SDK setup.
    pause
    exit /b 1
  )
)

dotnet build "src\PulseBar.csproj" -c Release -p:PulseBarTfm=%TFM% --no-restore --disable-build-servers -nr:false -p:UseSharedCompilation=false
if %errorlevel% neq 0 (
  echo.
  echo [!] Build failed. Review the compiler errors above.
  pause
  exit /b 1
)

set "EXE_PATH=src\bin\Release\%TFM%\PulseBar.exe"
if not exist "%EXE_PATH%" (
  echo [!] Built executable not found at: %EXE_PATH%
  pause
  exit /b 1
)

if defined DIAG_FLAG (
  echo [*] Launching %EXE_PATH% with --diag logging...
  start "" /D "%~dp0src\bin\Release\%TFM%" "%~dp0%EXE_PATH%" %DIAG_FLAG%
) else (
  echo [*] Launching %EXE_PATH%...
  start "" /D "%~dp0src\bin\Release\%TFM%" "%~dp0%EXE_PATH%"
)
timeout /t 2 /nobreak >nul

tasklist /FI "IMAGENAME eq PulseBar.exe" | find /I "PulseBar.exe" >nul
if %errorlevel% equ 0 (
  echo [+] PulseBar.exe is RUNNING. Look for the blue equalizer icon in your System Tray.
) else (
  echo [!] PulseBar.exe exited immediately after launch.
)

if defined DIAG_FLAG (
  if exist "%DIAG_LOG%" (
    echo.
    echo --- Startup Diagnostic Log ---
    type "%DIAG_LOG%"
    echo ------------------------------
  ) else if exist "pulsebar-diag.log" (
    echo.
    echo --- Startup Diagnostic Log ---
    type "pulsebar-diag.log"
    echo ------------------------------
  )
) else (
  echo [i] Tip: run "launch.bat --diag" if you need a startup diagnostic log.
)
pause
