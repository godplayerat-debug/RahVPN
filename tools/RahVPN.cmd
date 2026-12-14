@echo off
set ARCH=%PROCESSOR_ARCHITECTURE%
if defined PROCESSOR_ARCHITEW6432 set ARCH=%PROCESSOR_ARCHITEW6432%
if /I "%ARCH%"=="ARM64" (
  start "" "%~dp0arm64\VPN-Engine-v8.exe"
) else if /I "%ARCH%"=="x86" (
  echo RahVPN needs 64-bit Windows ^(x64 or ARM64^). 32-bit Windows is not supported.
  pause
) else (
  start "" "%~dp0x64\VPN-Engine-v8.exe"
)
