@echo off
rem Bone Weight Smoother installer launcher
rem Looks for your VNyan folder (or asks you to open it); asks for admin rights only if that folder needs them.
powershell -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1"
