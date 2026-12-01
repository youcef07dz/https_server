@echo off
setlocal
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
"%CSC%" /nologo /target:winexe /optimize+ /win32icon:"%~dp0httpsServer.ico" /out:"%~dp0httpsServer.exe" /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll "%~dp0Program.cs" "%~dp0Ui.cs" "%~dp0Server.cs" "%~dp0Qr.cs" "%~dp0Cert.cs"
if errorlevel 1 (
  echo Build failed.
  pause
  exit /b 1
)
echo Built %~dp0httpsServer.exe
