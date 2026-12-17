@echo off
setlocal
set "PATH=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer;%PATH%"
call "%MOA_VCVARS%" >nul
if errorlevel 1 exit /b 1
if /i "%~1"=="windows" goto windows
set "PATH=%VCToolsInstallDir%bin\Hostx64\x64;%CD%\.tools\nasm-2.16.03;%CD%\.tools\ffmake\usr\bin;%MOA_GIT%\usr\bin;%PATH%"
set "INCLUDE=%INCLUDE%;%CD%\tools\msvc-compat"
"%MOA_GIT%\bin\bash.exe" --noprofile --norc tools/build-ffmpeg.sh
if errorlevel 1 exit /b 1
if "%~1"=="libs" exit /b 0
set "FF=.tools\ffreader"
cl /nologo /O2 /W4 /EHsc /std:c++17 /MT /utf-8 /I"%FF%\include" /Fo"%FF%\FrameReader.obj" src\Native\FrameReader.cpp /link /LIBPATH:"%FF%\bin" /LIBPATH:"%FF%\lib" avformat.lib avcodec.lib avutil.lib swscale.lib /OUT:"%FF%\bin\MoaView.FrameReader.exe"
if errorlevel 1 exit /b 1
exit /b 0
:windows
cl /nologo /O2 /W4 /EHsc /std:c++17 /MT /utf-8 /Fo.tools\winreader\WindowsFrameReader.obj src\Native\WindowsFrameReader.cpp /link mfplat.lib mfreadwrite.lib mfuuid.lib ole32.lib /OUT:.tools\winreader\MoaView.FrameReader.exe
exit /b %errorlevel%
