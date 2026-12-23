@echo off
setlocal
cd /d "%~dp0"
set "CSC=%windir%\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
if not exist "%CSC%" (
  echo Missing 64-bit .NET Framework compiler.
  exit /b 1
)
if not exist dist mkdir dist
"%CSC%" /nologo /optimize+ /platform:x64 /target:winexe /main:Viewer /out:dist\CD-Mavica-Viewer.exe src\*.cs
if errorlevel 1 exit /b 1
echo Built dist\CD-Mavica-Viewer.exe
