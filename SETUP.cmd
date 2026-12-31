@echo off
setlocal
set "TO=%USERPROFILE%\Tele2Drive-Bar"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (echo This needs 64-bit Windows 10 or 11. & pause & exit /b 1)
if not exist "%TO%" mkdir "%TO%"
copy /y "%~dp0source\*.cs" "%TO%\" >nul
"%CSC%" /nologo /target:winexe /codepage:65001 /optimize+ /nowarn:108 /out:"%TO%\Tele2DriveBar.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll "%TO%\Bar.cs" "%TO%\Queue.cs" "%TO%\Setup.cs"
if errorlevel 1 (echo Could not build. If the progress bar is open, close it from its icon near the clock and try again. & pause & exit /b 1)
"%TO%\Tele2DriveBar.exe" --setup
