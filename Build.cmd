@echo off
cd /d "%~dp0"
where dotnet >nul 2>nul
if errorlevel 1 (
 echo Install the .NET 8 SDK and try again.
 pause
 exit /b 1
)
dotnet run --project Tests\Tests.csproj -c Release
if errorlevel 1 goto failed
dotnet publish Desktop\Desktop.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o "%~dp0publish"
if errorlevel 1 goto failed
echo Build complete. Run publish\LiveryWorkbench.exe
pause
exit /b 0
:failed
echo Build failed. See messages above.
pause
exit /b 1
