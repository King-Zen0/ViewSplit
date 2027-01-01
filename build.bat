@echo off
setlocal
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set WPF=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\WPF

"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ ^
  /out:"%~dp0ViewSplit.exe" ^
  /win32icon:"%~dp0ViewSplit.ico" ^
  /win32manifest:"%~dp0app.manifest" ^
  /resource:"%~dp0Window.xaml",Window.xaml ^
  /r:"%WPF%\PresentationFramework.dll" ^
  /r:"%WPF%\PresentationCore.dll" ^
  /r:"%WPF%\WindowsBase.dll" ^
  /r:System.dll ^
  /r:System.Core.dll ^
  /r:System.Xaml.dll ^
  /r:System.Windows.Forms.dll ^
  "%~dp0AssemblyInfo.cs" ^
  "%~dp0Program.cs" ^
  "%~dp0Art.cs" ^
  "%~dp0Job.cs" ^
  "%~dp0Plan.cs" ^
  "%~dp0Sheet.cs" ^
  "%~dp0Board.cs" ^
  "%~dp0Shell.cs"

if errorlevel 1 (
  echo Build failed.
  exit /b 1
)
echo Built "%~dp0ViewSplit.exe" successfully.
