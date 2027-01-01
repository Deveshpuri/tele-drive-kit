@echo off
setlocal
set "TO=%USERPROFILE%\Tele2Drive-Bar"
set "CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (echo This needs 64-bit Windows 10 or 11. & pause & exit /b 1)
if not exist "%~dp0source\Setup.cs" (echo Unzip the whole download first: right-click the zip, Extract All. & pause & exit /b 1)
if not exist "%TO%" mkdir "%TO%"
rem the bar must be closed before it can be rebuilt
taskkill /f /im Tele2DriveBar.exe >nul 2>&1 && ping -n 3 127.0.0.1 >nul
copy /y "%~dp0source\*.cs" "%TO%\" >nul
copy /y "%~dp0source\*.js" "%TO%\" >nul
"%CSC%" /nologo /target:winexe /codepage:65001 /optimize+ /nowarn:108 /out:"%TO%\Tele2DriveBar.exe" /r:System.Windows.Forms.dll /r:System.Drawing.dll /r:System.Web.Extensions.dll "%TO%\Bar.cs" "%TO%\Queue.cs" "%TO%\Setup.cs" "%TO%\Share.cs"
if errorlevel 1 (echo Could not build the progress bar. & pause & exit /b 1)
"%TO%\Tele2DriveBar.exe" --setup
