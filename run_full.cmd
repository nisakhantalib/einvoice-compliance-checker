@echo off
rem Starts SQL Server and MongoDB in Docker, then starts Semak against them. Opens http://localhost:5080
cd /d "%~dp0"
docker compose up -d
echo Waiting 25 seconds for SQL Server to start...
timeout /t 25 /nobreak > nul
dotnet run --project src\Semak.Web --launch-profile full
pause
