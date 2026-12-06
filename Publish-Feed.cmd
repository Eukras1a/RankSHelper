@echo off
setlocal
if not defined DALAMUD_HOME set "DALAMUD_HOME=%APPDATA%\XIVLauncherCN\addon\Hooks\dev"

dotnet build "%~dp0RankSHelper.csproj" -c Release && (
    powershell.exe -NoLogo -NoProfile -ExecutionPolicy RemoteSigned -File "%~dp0Publish-Feed.ps1"
)
set "publishResult=%errorlevel%"
pause
exit /b %publishResult%
