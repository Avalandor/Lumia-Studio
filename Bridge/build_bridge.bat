@echo off
setlocal
call "C:\Program Files (x86)\Microsoft Visual Studio\18\BuildTools\VC\Auxiliary\Build\vcvars64.bat" >nul
if errorlevel 1 exit /b 1

if not exist "%~dp0out" mkdir "%~dp0out"

cl.exe /nologo /LD /O2 /MT /EHsc /std:c++17 /W4 /guard:cf ^
  /external:I"%~dp0third_party\reshade\include" /external:W0 ^
  /I"%~dp0third_party\reshade\include" ^
  "%~dp0LumiaStudioBridge.cpp" ^
  /Fe:"%~dp0out\LumiaStudioBridge.addon64" ^
  /Fo:"%~dp0out\LumiaStudioBridge.obj" ^
  /link /DYNAMICBASE /NXCOMPAT /HIGHENTROPYVA /GUARD:CF kernel32.lib user32.lib ole32.lib windowscodecs.lib /IMPLIB:"%~dp0out\LumiaStudioBridge.lib"
if errorlevel 1 exit /b 1

echo.
echo Built successfully: %~dp0out\LumiaStudioBridge.addon64
