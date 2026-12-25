@echo off
rem Builds the solution and runs every test. Writes everything to build_log.txt in this folder.
cd /d "%~dp0"
echo ==== Semak build %date% %time% > build_log.txt
echo ---- SDKS >> build_log.txt
dotnet --list-sdks >> build_log.txt 2>&1
echo ---- RESTORE >> build_log.txt
dotnet restore Semak.slnx >> build_log.txt 2>&1
echo RESTORE_EXIT %errorlevel% >> build_log.txt
echo ---- BUILD >> build_log.txt
dotnet build Semak.slnx -c Release --no-restore -v minimal >> build_log.txt 2>&1
echo BUILD_EXIT %errorlevel% >> build_log.txt
echo ---- TEST >> build_log.txt
dotnet test Semak.slnx -c Release --no-build >> build_log.txt 2>&1
echo TEST_EXIT %errorlevel% >> build_log.txt
echo.
echo Finished. The result is in build_log.txt
pause
