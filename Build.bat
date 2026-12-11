@echo off
setlocal
cd /d "%~dp0"

set "MSBUILD="

if not defined MSBUILD if exist "%ProgramW6432%\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe" set "MSBUILD=%ProgramW6432%\Microsoft Visual Studio\18\Community\MSBuild\Current\Bin\MSBuild.exe"
if not defined MSBUILD if exist "%ProgramW6432%\Microsoft Visual Studio\18\Professional\MSBuild\Current\Bin\MSBuild.exe" set "MSBUILD=%ProgramW6432%\Microsoft Visual Studio\18\Professional\MSBuild\Current\Bin\MSBuild.exe"
if not defined MSBUILD if exist "%ProgramW6432%\Microsoft Visual Studio\18\Enterprise\MSBuild\Current\Bin\MSBuild.exe" set "MSBUILD=%ProgramW6432%\Microsoft Visual Studio\18\Enterprise\MSBuild\Current\Bin\MSBuild.exe"
if not defined MSBUILD if exist "%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe" set "MSBUILD=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe"

if not defined MSBUILD (
  echo MSBuild not found. Install Visual Studio with .NET desktop development.
  exit /b 1
)

echo.
echo Building MftViewer.csproj ...
"%MSBUILD%" "MftViewer.csproj" /p:Configuration=Debug /v:m /nologo
if errorlevel 1 (
  echo.
  echo Build failed.
  exit /b 1
)

echo.
echo Build OK.
exit /b 0
