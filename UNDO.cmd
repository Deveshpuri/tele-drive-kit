@echo off
"%USERPROFILE%\Tele2Drive-Bar\Tele2DriveBar.exe" --uninstall
taskkill /f /im Tele2DriveBar.exe >nul 2>&1
