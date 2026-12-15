@echo off
setlocal
cd /d "%~dp0"
echo [ArknightsEpDownloader] Publishing single-file EXE to publish\...
dotnet publish "ArknightsEpDownloader.csproj" -c Release -r win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false -o publish
if %errorlevel% neq 0 (
    echo [FAIL] Publish failed.
    exit /b %errorlevel%
)
del /q "publish\*.pdb" >nul 2>&1
echo [OK] Published to %cd%\publish\ArknightsEpDownloader.exe
