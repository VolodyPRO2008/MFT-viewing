@echo off
setlocal
cd /d "%~dp0"

set "APP=bin\Debug\MftViewer.exe"

if not exist "%APP%" (
  call "%~dp0Build.bat"
  if errorlevel 1 (
    echo.
    echo Build failed.
    pause
    exit /b 1
  )
)

start "" "%APP%" %*
exit /b 0
