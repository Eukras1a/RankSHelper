@echo off
setlocal
powershell.exe -NoLogo -NoProfile -ExecutionPolicy RemoteSigned -File "%~dp0Publish-Feed.ps1"
set "publishResult=%errorlevel%"
pause
exit /b %publishResult%
