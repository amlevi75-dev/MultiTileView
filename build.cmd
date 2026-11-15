@echo off
REM Builds a single self-contained TileView.exe (no .NET install needed on the target)
REM Requires the .NET 8 SDK on the build machine: https://dotnet.microsoft.com/download/dotnet/8.0
cd /d "%~dp0"
dotnet publish TileView.csproj -c Release -r win-x64 --self-contained true ^
  -p:PublishSingleFile=true -p:DebugType=none -o publish
if errorlevel 1 (
  echo.
  echo BUILD FAILED
  pause
  exit /b 1
)
echo.
echo Done: %~dp0publish\TileView.exe
pause
