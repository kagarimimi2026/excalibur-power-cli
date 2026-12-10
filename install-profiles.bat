@echo off
setlocal enabledelayedexpansion

net session >nul 2>&1
if errorlevel 1 (
    echo Error: Please run install-profiles.bat from an elevated ^(Administrator^) command prompt, e.g.:
    echo   sudo .\install-profiles.bat
    exit /b 1
)

set "ROOT=%~dp0"
set "PROFILES=%ROOT%profiles"
set "FORCE=0"
if /I "%~1"=="/force" set "FORCE=1"
if /I "%~1"=="--force" set "FORCE=1"

for %%F in (HighPerformance.pow Gaming.pow office.pow excalibur-wmi.inf) do (
    if not exist "%PROFILES%\%%F" (
        echo Error: Missing file "%PROFILES%\%%F".
        exit /b 1
    )
)

echo [1/2] Importing Excalibur Windows power plans...
call :InstallPlan "High Performance" "%PROFILES%\HighPerformance.pow" "a9932169-f1fb-4dff-9034-fe1c4ca1886e"
if errorlevel 1 exit /b 1

call :InstallPlan "Gaming" "%PROFILES%\Gaming.pow" "653fbb7f-248b-41d0-aa49-03fabbfd5e8e"
if errorlevel 1 exit /b 1

call :InstallPlan "Office" "%PROFILES%\office.pow" "5da85d85-eb0c-4710-a805-6da8bbcf1f02"
if errorlevel 1 exit /b 1

echo.
echo [2/2] Granting non-admin and LOCAL SERVICE WMI access to RW_GMWMI...
powershell -NoProfile -ExecutionPolicy Bypass -Command ^
  "$inf = '%PROFILES%\excalibur-wmi.inf'; " ^
  "Add-Type -TypeDefinition 'using System; using System.Runtime.InteropServices; public static class WmiCfg { [DllImport(\"setupapi.dll\", SetLastError=true, CharSet=CharSet.Unicode)] public static extern IntPtr SetupOpenInfFileW(string FileName, IntPtr InfClass, uint InfStyle, out uint ErrorLine); [DllImport(\"setupapi.dll\", SetLastError=true)] public static extern void SetupCloseInfFile(IntPtr InfHandle); [DllImport(\"setupapi.dll\", SetLastError=true, CharSet=CharSet.Unicode)] public static extern bool SetupConfigureWmiFromInfSectionW(IntPtr InfHandle, string SectionName, uint Flags); }'; " ^
  "$errLine = [uint32]0; $h = [WmiCfg]::SetupOpenInfFileW($inf, [IntPtr]::Zero, 2, [ref]$errLine); " ^
  "if ($h -eq [IntPtr]::new(-1)) { throw ('SetupOpenInfFileW failed, err=' + [Runtime.InteropServices.Marshal]::GetLastWin32Error()) }; " ^
  "try { if (-not [WmiCfg]::SetupConfigureWmiFromInfSectionW($h, 'Excalibur.WMI', 0)) { throw ('SetupConfigureWmiFromInfSectionW failed, err=' + [Runtime.InteropServices.Marshal]::GetLastWin32Error()) } } finally { [WmiCfg]::SetupCloseInfFile($h) }; " ^
  "Write-Host '[OK] WMI security ACL applied for {644C5791-B7B0-4123-A90B-E93876E0DAAD}.'"
if errorlevel 1 exit /b 1

echo.
echo Installed power schemes:
powercfg /list
echo.
echo Done! You can now run without elevation:
echo   .\bin\excalibur-power.exe status
echo   .\bin\excalibur-power.exe info
echo   .\bin\excalibur-power.exe set office^|gaming^|high
exit /b 0

:InstallPlan
set "PLAN_NAME=%~1"
set "POW_FILE=%~2"
set "PLAN_GUID=%~3"

powercfg /list | findstr /I "%PLAN_GUID%" >nul 2>&1
if not errorlevel 1 (
    if "!FORCE!"=="1" (
        echo [Reinstall] Removing existing %PLAN_NAME% ^(%PLAN_GUID%^)...
        powercfg /setactive 381b4222-f694-41f0-9685-ff5bb260df2e >nul 2>&1
        powercfg /delete %PLAN_GUID% >nul 2>&1
    ) else (
        echo [OK] %PLAN_NAME% ^(%PLAN_GUID%^) is already installed. ^(Pass --force to reimport.^)
        exit /b 0
    )
)

echo [Install] Importing %PLAN_NAME% from "%~nx2" ^(%PLAN_GUID%^)...
powercfg /import "%POW_FILE%" %PLAN_GUID%
if errorlevel 1 (
    echo Error: Failed to import %PLAN_NAME% ^(%PLAN_GUID%^).
    exit /b 1
)
exit /b 0
