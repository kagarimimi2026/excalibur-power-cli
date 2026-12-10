@echo off
setlocal
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" (
    echo Error: csc.exe not found at %CSC%
    exit /b 1
)
if not exist "%~dp0bin" mkdir "%~dp0bin"
"%CSC%" /nologo /optimize+ /platform:anycpu /target:exe /r:System.Management.dll /out:"%~dp0bin\excalibur-power.exe" "%~dp0src\Program.cs"
if errorlevel 1 exit /b 1
echo Built "%~dp0bin\excalibur-power.exe"
