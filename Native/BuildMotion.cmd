@echo off
setlocal
set "VSWHERE=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer\vswhere.exe"
if not exist "%VSWHERE%" exit /b 42
for /f "usebackq tokens=*" %%i in (`"%VSWHERE%" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath`) do set "VSROOT=%%i"
if not defined VSROOT exit /b 42
call "%VSROOT%\VC\Auxiliary\Build\vcvars64.bat" >nul
if errorlevel 1 exit /b 1
pushd "%~1"
cl.exe /nologo /LD /O2 /EHsc /MT /std:c++17 /utf-8 /W4 "%~dp0FoldMotion.cpp" "%~dp0Backdrop.cpp" /link /OUT:FoldMotion.dll d3d11.lib dcomp.lib windowsapp.lib CoreMessaging.lib user32.lib dxguid.lib
set "rc=%errorlevel%"
popd
exit /b %rc%
