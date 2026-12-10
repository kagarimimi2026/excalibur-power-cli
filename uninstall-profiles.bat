@echo off
setlocal

net session >nul 2>&1
if errorlevel 1 (
    echo Error: Please run uninstall-profiles.bat from an elevated ^(Administrator^) command prompt, e.g.:
    echo   sudo .\uninstall-profiles.bat
    exit /b 1
)

echo Switching active power scheme to Balanced before removal...
powercfg /setactive 381b4222-f694-41f0-9685-ff5bb260df2e >nul 2>&1

for %%G in (
    a9932169-f1fb-4dff-9034-fe1c4ca1886e
    653fbb7f-248b-41d0-aa49-03fabbfd5e8e
    5da85d85-eb0c-4710-a805-6da8bbcf1f02
) do (
    powercfg /list | findstr /I "%%G" >nul 2>&1
    if not errorlevel 1 (
        echo Removing power scheme %%G...
        powercfg /delete %%G
    )
)

echo.
echo Remaining power schemes:
powercfg /list
echo Done.
