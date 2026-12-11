@echo off
setlocal
powershell.exe -NoLogo -NoProfile -ExecutionPolicy RemoteSigned -File "%~dp0Publish-Feed.ps1" -Build
set "publishResult=%errorlevel%"
pause
exit /b %publishResult%
