@echo off
rem Builds the Prompter3 installer (Inno Setup 7).
rem
rem   1. publishes the program self-contained (Release, win-x64): the target PC needs no .NET
rem   2. compiles setup\Prompter3.iss
rem
rem The finished installer lands in publish\ (Prompter3-Setup-<version>.exe).
rem The version is set in Prompter3\Prompter3.csproj (Version, AssemblyVersion, FileVersion);
rem raise its last digit before every new setup. Keep this file ASCII with CRLF line endings.

setlocal
cd /d "%~dp0.."

echo === 1/2  publishing ===
if exist "setup\app" rmdir /s /q "setup\app"
dotnet publish Prompter3\Prompter3.csproj -c Release -r win-x64 --self-contained true -o "setup\app"
if errorlevel 1 goto :failed

rem The pdb files are of no use on a broadcast PC.
del /q "setup\app\*.pdb" 2>nul

echo.
echo === 2/2  compiling the installer ===
set "ISCC=%ProgramFiles%\Inno Setup 7\ISCC.exe"
if not exist "%ISCC%" set "ISCC=%ProgramFiles(x86)%\Inno Setup 7\ISCC.exe"
if not exist "%ISCC%" (
  echo Inno Setup 7 not found. Expected at "%ProgramFiles%\Inno Setup 7\ISCC.exe".
  goto :failed
)

if not exist "publish" mkdir "publish"
"%ISCC%" "setup\Prompter3.iss"
if errorlevel 1 goto :failed

echo.
echo Done. The installer is in publish\.
exit /b 0

:failed
echo.
echo BUILD FAILED
exit /b 1
