@echo off
setlocal
cd /d "%~dp0"

where dotnet >nul 2>nul
if %errorlevel% neq 0 (
  echo [!] .NET SDK was not found in PATH.
  echo     Install .NET 10 LTS SDK ^(or newer^) from: https://dotnet.microsoft.com/download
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
  echo [!] PulseBar requires .NET 10 LTS SDK or newer ^(.NET 8/9 reached End of Support Nov 10, 2026^). Detected .NET %SDK_MAJOR%.
  echo     Download .NET 10 LTS SDK from: https://dotnet.microsoft.com/download
  pause
  exit /b 1
)

set "TFM=net%SDK_MAJOR%.0-windows10.0.19041.0"
set "RID=win-x64"
if /i "%PROCESSOR_ARCHITECTURE%"=="ARM64" set "RID=win-arm64"
if /i "%PROCESSOR_ARCHITEW6432%"=="ARM64" set "RID=win-arm64"
set "DEFAULT_DIR=%LOCALAPPDATA%\Programs\PulseBar"
if not defined LOCALAPPDATA set "DEFAULT_DIR=%USERPROFILE%\AppData\Local\PulseBar"

echo ==================================================
echo  PulseBar Release Builder (.NET %SDK_MAJOR% / %RID%)
echo ==================================================
echo Default release folder: %DEFAULT_DIR%
echo.
set "CHOICE="
set /p "CHOICE=Press ENTER for default, type a custom path, or type B to browse: "

set "TARGET_DIR="
if not defined CHOICE goto :USE_DEFAULT
setlocal EnableDelayedExpansion
if /i "!CHOICE!"=="B" (
  endlocal
  goto :BROWSE
)
for /f "delims=" %%c in ("!CHOICE!") do (
  endlocal
  set "TARGET_DIR=%%c"
)
goto :NORMALIZE_DIR

:BROWSE
set "TARGET_DIR="
where powershell >nul 2>nul
if %errorlevel% neq 0 (
  echo [!] PowerShell is unavailable or blocked. Please type a folder path instead.
  pause
  exit /b 1
)
for /f "usebackq delims=" %%f in (`powershell -STA -NoProfile -Command "Add-Type -AssemblyName System.Windows.Forms; $d = New-Object System.Windows.Forms.FolderBrowserDialog; $d.Description = 'Select folder for PulseBar release files'; if($d.ShowDialog() -eq 'OK'){ $d.SelectedPath }"`) do set "TARGET_DIR=%%f"
if not defined TARGET_DIR (
  echo [!] No folder selected ^(or PowerShell dialog blocked by policy^). Cancelled.
  pause
  exit /b 1
)
goto :NORMALIZE_DIR

:USE_DEFAULT
set "TARGET_DIR=%DEFAULT_DIR%"

:NORMALIZE_DIR
if not defined TARGET_DIR (
  echo [!] No folder selected. Cancelled.
  pause
  exit /b 1
)
rem Use PowerShell safely via environment variable (no embedded quotes/backslashes) to strip quotes, expand %VAR%, trim spaces, and preserve ! characters
set "NORM_DIR="
where powershell >nul 2>nul
if %errorlevel% neq 0 goto :AFTER_NORM
for /f "usebackq delims=" %%e in (`powershell -NoProfile -Command "$p=$env:TARGET_DIR;if($p){$q=[char]34;$bs=[char]92;$sl=[char]47;$p=$p.Replace([string]$q,'').Trim();$p=[Environment]::ExpandEnvironmentVariables($p).TrimEnd([char[]]@($bs,[char]32));if($p -match '^[A-Za-z]:$'){$p=$p+$bs+'PulseBar'};if($p -eq $bs -or $p -eq $sl -or $p.Length -lt 3){Write-Output '__INVALID__'}else{Write-Output $p}}"`) do set "NORM_DIR=%%e"
:AFTER_NORM
if "%NORM_DIR%"=="__INVALID__" (
  echo [!] Invalid release path. Cancelled.
  pause
  exit /b 1
)
if defined NORM_DIR set "TARGET_DIR=%NORM_DIR%"
:STRIP_SLASH
if "%TARGET_DIR:~-1%"=="\" (
  set "TARGET_DIR=%TARGET_DIR:~0,-1%"
  goto :STRIP_SLASH
)
if "%TARGET_DIR:~-1%"==":" set "TARGET_DIR=%TARGET_DIR%\PulseBar"
if not defined TARGET_DIR (
  echo [!] Invalid release path. Cancelled.
  pause
  exit /b 1
)
set "SRC_ROOT=%~dp0"
if "%SRC_ROOT:~-1%"=="\" set "SRC_ROOT=%SRC_ROOT:~0,-1%"
if /i "%TARGET_DIR%"=="%SRC_ROOT%" (
  echo [!] Cannot publish directly into the source folder. Choose a different folder ^(e.g. %DEFAULT_DIR%^).
  pause
  exit /b 1
)

echo.
echo Build mode:
echo   [ENTER] Portable Standalone (Recommended - runs on ANY Windows 10/11 PC with NO .NET SDK or runtime needed)
echo   [S]     Standard (~2 MB - smaller, requires .NET 10+ Desktop Runtime on target PC)
set "MODE_ARGS=--self-contained true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true"
set "MODE_CHOICE="
set /p "MODE_CHOICE=Select mode [ENTER / S]: "
if /i "%MODE_CHOICE%"=="S" set "MODE_ARGS=--no-self-contained"

echo.
echo [*] Restoring packages for %TFM% (%RID%)...
taskkill /IM PulseBar.exe >nul 2>nul
for /l %%I in (1,1,3) do (
  tasklist /FI "IMAGENAME eq PulseBar.exe" 2>nul | find /I "PulseBar.exe" >nul && timeout /t 1 /nobreak >nul
)
tasklist /FI "IMAGENAME eq PulseBar.exe" 2>nul | find /I "PulseBar.exe" >nul && taskkill /IM PulseBar.exe /F >nul 2>nul
dotnet restore "src\PulseBar.csproj" -p:PulseBarTfm=%TFM% -r %RID% --disable-build-servers
if %errorlevel% neq 0 (
  echo [!] Package restore failed.
  pause
  exit /b 1
)

echo [*] Publishing %RID% release to "%TARGET_DIR%"...
dotnet publish "src\PulseBar.csproj" -c Release -p:PulseBarTfm=%TFM% -r %RID% -p:PublishSingleFile=true -p:DebugType=none -p:DebugSymbols=false %MODE_ARGS% --no-restore --disable-build-servers -nr:false -p:UseSharedCompilation=false -o "%TARGET_DIR%"
if %errorlevel% neq 0 (
  echo [!] Publish failed.
  pause
  exit /b 1
)

dotnet build-server shutdown >nul 2>nul
if exist "%TARGET_DIR%\PulseBar.ico" del /f /q "%TARGET_DIR%\PulseBar.ico" >nul 2>nul
if /i not "%MODE_CHOICE%"=="S" (
  for %%F in (PulseBar.dll PulseBar.pdb PulseBar.deps.json PulseBar.runtimeconfig.json) do (
    if exist "%TARGET_DIR%\%%F" del /f /q "%TARGET_DIR%\%%F" >nul 2>nul
  )
)
copy /y "uninstall.bat" "%TARGET_DIR%\uninstall.bat" >nul
if %errorlevel% neq 0 (
  echo [!] Warning: failed to copy uninstall.bat into "%TARGET_DIR%".
)
if exist "LICENSE" copy /y "LICENSE" "%TARGET_DIR%\PulseBar-LICENSE.txt" >nul
cd /d "%TEMP%"

echo.
echo [+] Minimal release ready at: %TARGET_DIR% (PulseBar.exe + uninstall.bat + PulseBar-LICENSE.txt)
echo [*] Portable builds work on any second PC or GitHub Release without installing .NET.
echo [*] User settings are stored automatically in %%LOCALAPPDATA%%\PulseBar so this folder stays clean.
set "MAKE_SHORTCUT="
set /p "MAKE_SHORTCUT=Create a Start Menu shortcut for PulseBar? (Y/N) [Default: N]: "
if /i "%MAKE_SHORTCUT%"=="Y" (
  where powershell >nul 2>nul && (
    powershell -NoProfile -Command "$ws=New-Object -ComObject WScript.Shell;$dir=$env:TARGET_DIR;$lnk=Join-Path $env:APPDATA 'Microsoft\Windows\Start Menu\Programs\PulseBar.lnk';$s=$ws.CreateShortcut($lnk);$s.TargetPath=Join-Path $dir 'PulseBar.exe';$s.WorkingDirectory=$dir;$s.Description='PulseBar Taskbar Media Visualizer';$s.Save()" >nul 2>nul && (
      echo [+] Added Start Menu shortcut.
    ) || (
      echo [!] Could not create Start Menu shortcut.
    )
  )
)
set "RUN_NOW="
set /p "RUN_NOW=Launch PulseBar now? (Y/N): "
if /i "%RUN_NOW%"=="Y" start "" /D "%TARGET_DIR%" "%TARGET_DIR%\PulseBar.exe"
