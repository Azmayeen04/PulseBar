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
if exist "%SCRIPT_DIR%\src\PulseBar.csproj" (
  echo [!] Source code folder detected: %SCRIPT_DIR%
  echo [!] Refusing to run uninstall.bat inside a source/development project.
  echo [!] To remove PulseBar, run uninstall.bat from your extracted release folder
  echo     ^(or manually delete build outputs like src\bin and src\obj^).
  popd >nul 2>nul
  pause
  exit /b 1
)
if not exist "%SCRIPT_DIR%\PulseBar.exe" (
  echo [!] PulseBar.exe was not found in: %SCRIPT_DIR%
  echo [!] Refusing to delete files from a folder that does not look like a PulseBar install.
  popd >nul 2>nul
  pause
  exit /b 1
)
echo Target folder: %SCRIPT_DIR%
if defined LOCALAPPDATA (
  echo Settings/logs: %LOCALAPPDATA%\PulseBar
) else (
  echo Settings/logs: [LOCALAPPDATA is not set - AppData cleanup will be skipped]
)
echo.
set "CONFIRM="
set /p "CONFIRM=Stop PulseBar, remove Startup entries & delete program files? (Y/N): "
if not defined CONFIRM goto :SKIP_REMOVE
set "CONFIRM=%CONFIRM:"=%"
set "CONFIRM=%CONFIRM: =%"
if /i "%CONFIRM%"=="Y" goto :ASK_SETTINGS
if /i "%CONFIRM%"=="YES" goto :ASK_SETTINGS
goto :SKIP_REMOVE

:ASK_SETTINGS
set "DELETE_DATA=0"
if not defined LOCALAPPDATA goto :DO_UNINSTALL
echo.
set "DEL_CHOICE="
set /p "DEL_CHOICE=Also delete saved settings, presets & logs in %LOCALAPPDATA%\PulseBar? (Y/N) [Default: N]: "
if not defined DEL_CHOICE goto :DO_UNINSTALL
set "DEL_CHOICE=%DEL_CHOICE:"=%"
set "DEL_CHOICE=%DEL_CHOICE: =%"
if /i "%DEL_CHOICE%"=="Y" set "DELETE_DATA=1"
if /i "%DEL_CHOICE%"=="YES" set "DELETE_DATA=1"
goto :DO_UNINSTALL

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
set "START_MENU_LNK=%APPDATA%\Microsoft\Windows\Start Menu\Programs\PulseBar.lnk"
if defined APPDATA if exist "%START_MENU_LNK%" (
  del /f /q "%START_MENU_LNK%" >nul 2>nul
  if exist "%START_MENU_LNK%" (
    echo [!] Warning: could not remove Start Menu shortcut.
    set "HAS_FAIL=1"
  ) else (
    echo [+] Removed Start Menu shortcut.
  )
)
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

for %%F in (
  PulseBar.exe PulseBar.dll PulseBar.pdb PulseBar.deps.json PulseBar.runtimeconfig.json PulseBar.ico
  PulseBar-LICENSE.txt pulsebar-diag.log pulsebar-diag.txt
) do (
  if exist "%SCRIPT_DIR%\%%F" del /f /q "%SCRIPT_DIR%\%%F" >nul 2>nul
)

if "%DELETE_DATA%"=="0" (
  if defined LOCALAPPDATA if exist "%LOCALAPPDATA%\PulseBar" (
    echo [+] Kept saved settings and presets in "%LOCALAPPDATA%\PulseBar".
  )
  goto :AFTER_APPDATA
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
:AFTER_APPDATA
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
