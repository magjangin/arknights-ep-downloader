@echo off
cd /d "%~dp0"
if exist "publish\ArknightsEpDownloader.exe" (
    start "" "publish\ArknightsEpDownloader.exe"
) else if exist "bin\Release\net10.0\ArknightsEpDownloader.exe" (
    start "" "bin\Release\net10.0\ArknightsEpDownloader.exe"
) else (
    dotnet run --project "ArknightsEpDownloader.csproj" -c Release
)
