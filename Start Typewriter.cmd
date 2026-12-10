@echo off
if not exist "%~dp0output\native-checkpoint\app-settings\Typewriter.exe" (
  echo Run "Build Typewriter.ps1" to build the application first.
  pause
  exit /b 1
)
start "" "%~dp0output\native-checkpoint\app-settings\Typewriter.exe"
