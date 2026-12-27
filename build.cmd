@echo off
rem Builds DriverFit.exe with the C# compiler that is part of Windows. Nothing has to be installed.
rem   build.cmd                 builds DriverFit.exe here
rem   build.cmd "other.exe"     builds it somewhere else, for example while DriverFit is open
setlocal
set "NET=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
set "SRC=%~dp0src"
set "EXE=%~f1"
if "%~1"=="" set "EXE=%~dp0DriverFit.exe"
"%NET%\csc.exe" /nologo /target:winexe /platform:x64 /optimize+ /warn:4 /warnaserror+ ^
  /out:"%EXE%" /win32icon:"%SRC%\DriverFit.ico" /win32manifest:"%SRC%\app.manifest" ^
  /resource:"%SRC%\MainWindow.xaml",MainWindow.xaml /resource:"%SRC%\DriverFit.ico",DriverFit.ico ^
  /lib:"%NET%\WPF" /reference:PresentationFramework.dll,PresentationCore.dll,WindowsBase.dll,System.Xaml.dll,UIAutomationTypes.dll ^
  "%SRC%\*.cs"
if errorlevel 1 (echo BUILD FAILED. If DriverFit is open, close it first. & exit /b 1)
echo Built %EXE%
