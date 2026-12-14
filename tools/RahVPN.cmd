@echo off
set ARCH=%PROCESSOR_ARCHITECTURE%
if defined PROCESSOR_ARCHITEW6432 set ARCH=%PROCESSOR_ARCHITEW6432%
if /I "%ARCH%"=="ARM64" (
  start "" "%~dp0arm64\VPN-Engine-v8.exe"
) else (
  start "" "%~dp0x64\VPN-Engine-v8.exe"
)
