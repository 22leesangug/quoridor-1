@echo off
rem Quoridor online server. Needs the .NET SDK 8 or newer (https://dotnet.microsoft.com/download).
rem Usage: start-server.bat [port]   (default 5300)
chcp 65001 >nul
cd /d "%~dp0QuoridorServer"
dotnet run -c Release -- %1
pause
