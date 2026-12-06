@echo off
setlocal
dotnet build "%~dp0LumiaStudio.csproj" -c Release -o "%~dp0out"
if errorlevel 1 exit /b 1
echo.
echo Built successfully: %~dp0out\LumiaStudio.dll
