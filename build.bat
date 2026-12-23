@echo off
rem Builds LolScout.exe with the C# compiler that ships with Windows (.NET Framework 4.8). No SDK needed.
set CSC=%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe
if not exist "%CSC%" set CSC=%WINDIR%\Microsoft.NET\Framework\v4.0.30319\csc.exe
"%CSC%" /nologo /target:winexe /optimize /r:System.Web.Extensions.dll /r:System.Windows.Forms.dll /r:System.Drawing.dll /out:"%~dp0LolScout.exe" "%~dp0src\LolScout.cs"
if errorlevel 1 (echo Build failed. & exit /b 1)
echo Built %~dp0LolScout.exe
