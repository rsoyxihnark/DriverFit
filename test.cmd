@echo off
rem Compares DriverFit's findings with Windows' own answers, for one folder of drivers.
rem Usage: test.cmd "D:\folder with drivers"
setlocal
if "%~1"=="" (echo Usage: test.cmd "folder with drivers" & exit /b 2)
set "FOLDER=%~1"
set "CSC=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
set "OUT=%~dp0tests\out"
if not exist "%OUT%" mkdir "%OUT%"
"%CSC%" /nologo /platform:x64 /optimize+ /out:"%OUT%\CrossCheck.exe" "%~dp0src\Windows.cs" "%~dp0src\Engine.cs" "%~dp0tests\CrossCheck.cs" || exit /b 1

rem The ten parts do not depend on each other, so they run at the same time.
powershell -NoProfile -Command "$q = [char]34; $jobs = 1..10 | ForEach-Object { $job = Start-Process -FilePath (Join-Path $env:OUT 'CrossCheck.exe') -ArgumentList ($q + $env:FOLDER.TrimEnd('\') + $q), $_, 10 -NoNewWindow -PassThru -RedirectStandardOutput (Join-Path $env:OUT ('part' + $_ + '.txt')); $null = $job.Handle; $job }; $jobs | Wait-Process; 1..10 | ForEach-Object { Get-Content -LiteralPath (Join-Path $env:OUT ('part' + $_ + '.txt')) }; exit @($jobs | Where-Object { $_.ExitCode -ne 0 }).Count"
if errorlevel 1 (echo FAILED & exit /b 1)
echo ALL PARTS AGREE WITH WINDOWS
