@echo off
rem IP Tarayici derleme scripti - src\*.cs -> IP_Tarayici.exe
setlocal
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe
set OUT=%~dp0IP_Tarayici.exe

"%CSC%" /nologo /target:winexe /platform:anycpu /optimize+ /debug- ^
  /out:"%OUT%" ^
  /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Web.Extensions.dll ^
  "%~dp0src\AssemblyInfo.cs" "%~dp0src\Net.cs" "%~dp0src\Smb.cs" "%~dp0src\Updater.cs" "%~dp0src\ShareForm.cs" "%~dp0src\Remote.cs" "%~dp0src\RemoteForm.cs" "%~dp0src\ViewerForm.cs" "%~dp0src\MainForm.cs"

if errorlevel 1 (
  echo DERLEME HATASI
  exit /b 1
)
echo OK: %OUT%
