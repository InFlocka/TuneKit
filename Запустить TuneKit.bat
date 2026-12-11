@echo off
rem TuneKit launcher: asks for admin rights itself.
powershell.exe -NoProfile -ExecutionPolicy Bypass -STA -File "%~dp0TuneKit.ps1"
