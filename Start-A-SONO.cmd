@echo off
setlocal
cd /d "%~dp0"
dotnet --list-runtimes 2>nul | findstr /C:"Microsoft.AspNetCore.App 10." >nul
if errorlevel 1 (
  echo Install the ASP.NET Core Runtime 10 from https://dotnet.microsoft.com/download/dotnet/10.0
  pause
  exit /b 1
)
set "Asono__DataDirectory=%~dp0LocalData"
echo A-SONO will be available at http://localhost:5184
echo Keep this window open while using the application.
cd /d "%~dp0runtime"
dotnet ASono.dll --urls http://localhost:5184
if errorlevel 1 pause
