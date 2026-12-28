@echo off
setlocal
set "PATH=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer;%PATH%"
call "%MOA_VCVARS%" >nul
if errorlevel 1 exit /b 1
set "PATH=%CD%\.tools\python\Scripts;%CD%\.tools\nasm-2.16.03;%PATH%"
call "%~dp0BuildImageLibraries.cmd"
if errorlevel 1 exit /b 1
set "AV=.tools\libavif-1.4.2"
set "DAV=%AV%\ext\dav1d"
if not exist "%DAV%\build\build.ninja" (
  meson setup "%DAV%\build" "%DAV%" --buildtype=release --default-library=static -Db_vscrt=mt -Denable_tools=false -Denable_examples=false -Denable_tests=false -Denable_asm=true
  if errorlevel 1 exit /b 1
)
ninja -C "%DAV%\build" -j 4
if errorlevel 1 exit /b 1
cmake -S "%AV%" -B .tools\av-build -G Ninja -DCMAKE_BUILD_TYPE=Release -DCMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded -DBUILD_SHARED_LIBS=OFF -DAVIF_CODEC_DAV1D=LOCAL -DAVIF_LIBYUV=OFF -DAVIF_BUILD_APPS=OFF -DAVIF_BUILD_TESTS=OFF
if errorlevel 1 exit /b 1
cmake --build .tools\av-build -j 4
if errorlevel 1 exit /b 1
set "WP=.tools\libwebp-1.6.0"
cmake -S "%WP%" -B .tools\wp-build -G Ninja -DCMAKE_BUILD_TYPE=Release -DCMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded -DBUILD_SHARED_LIBS=OFF -DWEBP_BUILD_ANIM_UTILS=OFF -DWEBP_BUILD_CWEBP=OFF -DWEBP_BUILD_DWEBP=OFF -DWEBP_BUILD_GIF2WEBP=OFF -DWEBP_BUILD_IMG2WEBP=OFF -DWEBP_BUILD_VWEBP=OFF -DWEBP_BUILD_WEBPINFO=OFF -DWEBP_BUILD_LIBWEBPMUX=OFF -DWEBP_BUILD_WEBPMUX=OFF -DWEBP_BUILD_EXTRAS=OFF
if errorlevel 1 exit /b 1
cmake --build .tools\wp-build -j 4 --target webpdecoder webpdemux
if errorlevel 1 exit /b 1
if "%1"=="libs" exit /b 0
rc /nologo /fo .tools\native\FileIcons.res .tools\native\file-icons\Formats.rc
if errorlevel 1 exit /b 1
link /nologo /dll /noentry /machine:x64 /brepro /out:.tools\native\MoaFileIcons.dll .tools\native\FileIcons.res
if errorlevel 1 exit /b 1
cl /nologo /LD /MT /EHsc /O2 /W4 /std:c++17 /utf-8 /Fo.tools\native\MoaPdf.obj src\Native\MoaPdf.cpp windowsapp.lib shlwapi.lib shcore.lib /link /OUT:.tools\native\MoaPdf.dll /IMPLIB:.tools\native\MoaPdf.lib
if errorlevel 1 exit /b 1
cl /nologo /LD /MT /EHsc /O2 /W4 /std:c++17 /utf-8 /Fo.tools\native\MoaDisplay.obj src\Native\MoaDisplay.cpp d3d11.lib d2d1.lib dxgi.lib shcore.lib user32.lib gdi32.lib /link /OUT:.tools\native\MoaDisplay.dll /IMPLIB:.tools\native\MoaDisplay.lib
if errorlevel 1 exit /b 1
cl /nologo /LD /MT /EHsc /O2 /W4 /std:c++17 /utf-8 /I".tools\imaging\include" /Fo.tools\native\MoaHeif.obj src\Native\MoaHeif.cpp .tools\imaging\lib\heif.lib /link /OUT:.tools\native\MoaHeif.dll /IMPLIB:.tools\native\MoaHeif.lib
if errorlevel 1 exit /b 1
cl /nologo /LD /MT /EHsc /O2 /W4 /std:c++17 /utf-8 /I".tools\imaging\include" /Fo.tools\native\MoaColor.obj src\Native\MoaColor.cpp .tools\imaging\lib\lcms2.lib /link /OUT:.tools\native\MoaColor.dll /IMPLIB:.tools\native\MoaColor.lib
if errorlevel 1 exit /b 1
cl /nologo /LD /MT /O2 /W4 /std:c11 /utf-8 /I"%WP%\src" /Fo.tools\native\MoaWebp.obj src\Native\MoaWebp.c .tools\wp-build\libwebpdemux.lib .tools\wp-build\libwebpdecoder.lib /link /OUT:.tools\native\MoaWebp.dll /IMPLIB:.tools\native\MoaWebp.lib
if errorlevel 1 exit /b 1
cl /nologo /LD /MT /O2 /W4 /std:c11 /utf-8 /I"%AV%\include" /Fo.tools\native\MoaAvif.obj src\Native\MoaAvif.c .tools\av-build\avif.lib /link /OUT:.tools\native\MoaAvif.dll /IMPLIB:.tools\native\MoaAvif.lib
if errorlevel 1 exit /b 1
if not "%1"=="check-heif" exit /b 0
cl /nologo /MT /EHsc /O2 /W4 /std:c++17 /utf-8 /I".tools\imaging\include" /Fo.tools\native\HeifFailureChecks.obj tests\Native\HeifFailureChecks.cpp .tools\imaging\lib\heif.lib /link /OUT:.tools\native\HeifFailureChecks.exe /IMPLIB:.tools\native\HeifFailureChecks.lib
if errorlevel 1 exit /b 1
set "PATH=%CD%\.tools\imaging\bin;%PATH%"
.tools\native\HeifFailureChecks.exe
exit /b %errorlevel%
