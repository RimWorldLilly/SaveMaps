@echo off
setlocal
cd /d "%~dp0"
echo Building SaveMaps for RimWorld 1.7...
dotnet build "Source\LocationGeneration\LocationGeneration.csproj" --configuration Release
if errorlevel 1 (
    echo.
    echo Build failed.
    pause
    exit /b 1
)
echo.
echo Build completed. Output: 1.7\Assemblies\
pause
