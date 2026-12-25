@echo off
setlocal
set "SCRIPT_DIR=%~dp0"
if "%SCRIPT_DIR:~-1%"=="\" set "SCRIPT_DIR=%SCRIPT_DIR:~0,-1%"
pushd "%~dp0" >nul 2>nul
if %errorlevel% neq 0 (
  echo [!] Could not open folder: "%SCRIPT_DIR%"
  pause
  exit /b 1
)

echo ==================================================
echo  PulseBar Uninstaller
echo ==================================================
echo Target folder: %SCRIPT_DIR%
if defined LOCALAPPDATA (
  echo Settings/logs: %LOCALAPPDATA%\PulseBar
) else (
  echo Settings/logs: [LOCALAPPDATA is not set - AppData cleanup will be skipped]
)
echo.
set "CONFIRM="
set /p "CONFIRM=Stop PulseBar, remove Startup entries, delete PulseBar files & settings? (Y/N): "
if not defined CONFIRM goto :SKIP_REMOVE
set "CONFIRM=%CONFIRM:"=%"
set "CONFIRM=%CONFIRM: =%"
if /i "%CONFIRM%"=="Y" goto :DO_UNINSTALL
if /i "%CONFIRM%"=="YES" goto :DO_UNINSTALL
goto :SKIP_REMOVE

:DO_UNINSTALL
echo.
echo [*] Stopping running PulseBar instances...
taskkill /IM PulseBar.exe >nul 2>nul
for /l %%I in (1,1,3) do (
  tasklist /FI "IMAGENAME eq PulseBar.exe" 2>nul | find /I "PulseBar.exe" >nul && timeout /t 1 /nobreak >nul
)
tasklist /FI "IMAGENAME eq PulseBar.exe" 2>nul | find /I "PulseBar.exe" >nul && taskkill /IM PulseBar.exe /F >nul 2>nul
timeout /t 1 /nobreak >nul

set "HAS_FAIL=0"
set "STARTUP_LNK=%APPDATA%\Microsoft\Windows\Start Menu\Programs\Startup\PulseBar.lnk"
if defined APPDATA if exist "%STARTUP_LNK%" (
  del /f /q "%STARTUP_LNK%" >nul 2>nul
  if exist "%STARTUP_LNK%" (
    echo [!] Warning: could not remove Windows Startup shortcut.
    set "HAS_FAIL=1"
  ) else (
    echo [+] Removed Windows Startup shortcut.
  )
)
reg query "HKCU\Software\Microsoft\Windows\CurrentVersion\Run" /v PulseBar >nul 2>nul && (
  reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Run" /v PulseBar /f >nul 2>nul && (
    echo [+] Removed Windows Startup registry entry.
  ) || (
    echo [!] Warning: could not remove Windows Startup registry entry.
    set "HAS_FAIL=1"
  )
)
reg query "HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run" /v PulseBar >nul 2>nul && (
  reg delete "HKCU\Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run" /v PulseBar /f >nul 2>nul
)

set "IS_SOURCE=0"
if exist "%SCRIPT_DIR%\src\PulseBar.csproj" set "IS_SOURCE=1"

if "%IS_SOURCE%"=="1" (
  if exist "%SCRIPT_DIR%\src\obj" (
    where dotnet >nul 2>nul && dotnet build-server shutdown >nul 2>nul
  )
  if exist "%SCRIPT_DIR%\src\bin" rmdir /s /q "%SCRIPT_DIR%\src\bin" 2>nul
  if exist "%SCRIPT_DIR%\src\obj" rmdir /s /q "%SCRIPT_DIR%\src\obj" 2>nul
  echo [+] Cleared PulseBar build artifacts ^(src\bin, src\obj^).
)

for %%F in (
  PulseBar.exe PulseBar.dll PulseBar.pdb PulseBar.deps.json PulseBar.runtimeconfig.json PulseBar.ico
  LICENSE pulsebar-diag.log pulsebar-diag.txt
  launch.bat build-release.bat
) do (
  if exist "%SCRIPT_DIR%\%%F" del /f /q "%SCRIPT_DIR%\%%F" >nul 2>nul
)

if "%IS_SOURCE%"=="1" (
  for %%F in (
    settings.json presets.json README.md LICENSE .gitignore
    .github\workflows\release.yml
    config\settings.json config\presets.json
    src\PulseBar.csproj src\app.manifest src\PulseBar.ico src\App.xaml src\App.xaml.cs
    src\Core\Models.cs src\Core\MediaAudioEngine.cs
    src\UI\VisualizerCanvas.cs src\UI\MainWindow.xaml src\UI\MainWindow.xaml.cs
    src\UI\FlyoutWindow.xaml src\UI\FlyoutWindow.xaml.cs
    src\UI\ContextMenuWindow.xaml src\UI\ContextMenuWindow.xaml.cs
    src\UI\SettingsWindow.xaml src\UI\SettingsWindow.xaml.cs
  ) do (
    if exist "%SCRIPT_DIR%\%%F" del /f /q "%SCRIPT_DIR%\%%F" >nul 2>nul
  )
  rmdir ".github\workflows" 2>nul
  rmdir ".github" 2>nul
  rmdir "src\Core" 2>nul
  rmdir "src\UI" 2>nul
  rmdir "src" 2>nul
  rmdir "config" 2>nul
)

if defined LOCALAPPDATA (
  if exist "%LOCALAPPDATA%\PulseBar\settings.json" del /f /q "%LOCALAPPDATA%\PulseBar\settings.json" >nul 2>nul
  if exist "%LOCALAPPDATA%\PulseBar\settings.json.tmp" del /f /q "%LOCALAPPDATA%\PulseBar\settings.json.tmp" >nul 2>nul
  if exist "%LOCALAPPDATA%\PulseBar\settings.json.corrupt" del /f /q "%LOCALAPPDATA%\PulseBar\settings.json.corrupt" >nul 2>nul
  if exist "%LOCALAPPDATA%\PulseBar\settings.json.*.corrupt" del /f /q "%LOCALAPPDATA%\PulseBar\settings.json.*.corrupt" >nul 2>nul
  if exist "%LOCALAPPDATA%\PulseBar\presets.json" del /f /q "%LOCALAPPDATA%\PulseBar\presets.json" >nul 2>nul
  if exist "%LOCALAPPDATA%\PulseBar\presets.json.tmp" del /f /q "%LOCALAPPDATA%\PulseBar\presets.json.tmp" >nul 2>nul
  if exist "%LOCALAPPDATA%\PulseBar\presets.json.corrupt" del /f /q "%LOCALAPPDATA%\PulseBar\presets.json.corrupt" >nul 2>nul
  if exist "%LOCALAPPDATA%\PulseBar\presets.json.*.corrupt" del /f /q "%LOCALAPPDATA%\PulseBar\presets.json.*.corrupt" >nul 2>nul
  if exist "%LOCALAPPDATA%\PulseBar\pulsebar-diag.log" del /f /q "%LOCALAPPDATA%\PulseBar\pulsebar-diag.log" >nul 2>nul
  if exist "%LOCALAPPDATA%\PulseBar\pulsebar-diag.log.old" del /f /q "%LOCALAPPDATA%\PulseBar\pulsebar-diag.log.old" >nul 2>nul
  if exist "%LOCALAPPDATA%\PulseBar\pulsebar-diag.txt" del /f /q "%LOCALAPPDATA%\PulseBar\pulsebar-diag.txt" >nul 2>nul
  if exist "%LOCALAPPDATA%\PulseBar\pulsebar-error.log" del /f /q "%LOCALAPPDATA%\PulseBar\pulsebar-error.log" >nul 2>nul
  if exist "%LOCALAPPDATA%\PulseBar\pulsebar-error.log.old" del /f /q "%LOCALAPPDATA%\PulseBar\pulsebar-error.log.old" >nul 2>nul
  rmdir "%LOCALAPPDATA%\PulseBar" 2>nul
  if exist "%LOCALAPPDATA%\PulseBar\settings.json" (
    echo [!] Warning: could not remove settings in "%LOCALAPPDATA%\PulseBar".
    set "HAS_FAIL=1"
  ) else if exist "%LOCALAPPDATA%\PulseBar" (
    echo [!] Note: "%LOCALAPPDATA%\PulseBar" still has extra files and was left intact.
  ) else (
    echo [+] Removed PulseBar AppData settings and logs.
  )
)
if defined TEMP if exist "%TEMP%\.net\PulseBar" rmdir /s /q "%TEMP%\.net\PulseBar" 2>nul

if exist "%SCRIPT_DIR%\PulseBar.exe" (
  echo [!] Warning: PulseBar.exe could not be deleted ^(still running, elevated, or in a protected folder^).
  set "HAS_FAIL=1"
)

if "%HAS_FAIL%"=="1" (
  echo.
  echo [!] Uninstall finished with warnings. uninstall.bat was kept so you can retry after closing PulseBar or running as Administrator.
  popd >nul 2>nul
  pause
  exit /b 1
)

echo [+] Removed PulseBar files safely without touching unrelated files.
echo [*] Uninstall completed. Press any key to delete this uninstaller and exit...
pause >nul

set "SELF_FILE=%~f0"
set "SELF_DIR=%SCRIPT_DIR%"
popd >nul 2>nul
if defined TEMP cd /d "%TEMP%"
(goto) 2>nul & del /f /q "%SELF_FILE%" >nul 2>nul & rmdir "%SELF_DIR%" 2>nul

:SKIP_REMOVE
echo [*] Uninstall cancelled. No files or settings were changed.
popd >nul 2>nul
pause
exit /b 0
