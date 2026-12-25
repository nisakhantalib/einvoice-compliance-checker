@echo off
rem Starts Semak with no installs: SQLite database and files on disk. Opens http://localhost:5080
cd /d "%~dp0"
dotnet run --project src\Semak.Web --launch-profile quickstart
pause
