@echo off
setlocal
rem Builds releases\<VERSION>\Sentinel.exe (C# 5, .NET Framework 4.8, x64): one file, with every file of modules\
rem embedded as a resource named modules/<Name>/<file>. Sentinel unpacks them to %ProgramFiles%\Sentinel\modules.
rem Modules live in modules\<Name>\<Name>.exe (+ sentinel.ini). To add one, put its folder there and rebuild.
rem To release a new version, change VERSION here and AssemblyVersion in Program.cs.
set VERSION=0.0.1
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" (echo csc.exe not found & exit /b 1)
cd /d "%~dp0"
if not exist modules (echo modules folder not found & exit /b 1)
set OUT=releases\%VERSION%
if exist "%OUT%" rmdir /s /q "%OUT%"
mkdir "%OUT%"

set RSP=%TEMP%\sentinel-modules.rsp
if exist "%RSP%" del "%RSP%"
for %%F in (modules\*) do echo /resource:"%%~fF",modules/%%~nxF>>"%RSP%"
for /d %%D in (modules\*) do (
  echo   module %%~nxD
  for %%F in ("%%D\*") do echo /resource:"%%~fF",modules/%%~nxD/%%~nxF>>"%RSP%"
)
if not exist "%RSP%" (echo no module files found & exit /b 1)

"%CSC%" /nologo /target:winexe /platform:x64 /optimize+ /debug- /langversion:5 /warn:0 ^
  /win32manifest:app.manifest /win32icon:Sentinel.ico /out:"%OUT%\Sentinel.exe" ^
  /reference:System.dll /reference:System.Core.dll /reference:System.Windows.Forms.dll /reference:System.Drawing.dll /reference:System.ServiceProcess.dll ^
  @"%RSP%" *.cs
set RC=%ERRORLEVEL%
del "%RSP%"
if not "%RC%"=="0" exit /b 1
echo Built %OUT%\Sentinel.exe
