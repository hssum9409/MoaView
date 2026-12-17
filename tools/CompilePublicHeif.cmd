@echo off
setlocal
call "%MOA_VCVARS%" >nul
if errorlevel 1 exit /b 1
set "PATH=%CD%\.tools\python\Scripts;%PATH%"
set "PREFIX=%CD%\.tools\public-heif"
set "CXXFLAGS=/utf-8 /we4530"
rem Compile the HEIF container reader against an external decoder ABI. Never link libde265 here.
cmake -S .tools\libheif-1.23.7 -B .tools\public-heif-build -G Ninja -DCMAKE_BUILD_TYPE=Release -DCMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded -DCMAKE_INSTALL_PREFIX="%PREFIX%" -DFFMPEG_ROOT="%CD%\.tools\ffreader" -DBUILD_SHARED_LIBS=ON -DENABLE_PLUGIN_LOADING=OFF -DWITH_FFMPEG_DECODER=ON -DWITH_FFMPEG_DECODER_PLUGIN=OFF -DWITH_LIBDE265=OFF -DWITH_X265=OFF -DWITH_X264=OFF -DWITH_OpenH264_DECODER=OFF -DWITH_AOM_DECODER=OFF -DWITH_AOM_ENCODER=OFF -DWITH_LIBSHARPYUV=OFF -DWITH_EXAMPLES=OFF -DWITH_GDK_PIXBUF=OFF -DBUILD_DOCUMENTATION=OFF -DBUILD_TESTING=OFF -DWITH_HEADER_COMPRESSION=OFF
if errorlevel 1 exit /b 1
cmake --build .tools\public-heif-build --target install -j 4
if errorlevel 1 exit /b 1
findstr /i /c:"WITH_FFMPEG_DECODER:BOOL=ON" .tools\public-heif-build\CMakeCache.txt >nul
if errorlevel 1 exit /b 1
dumpbin /nologo /dependents "%PREFIX%\bin\heif.dll" | findstr /i /c:"avcodec-62.dll" >nul
if errorlevel 1 exit /b 1
cl /nologo /LD /MT /EHsc /O2 /W4 /std:c++17 /utf-8 /I"%PREFIX%\include" /Fo"%PREFIX%\MoaHeif.obj" src\Native\MoaHeif.cpp "%PREFIX%\lib\heif.lib" /link /OUT:"%PREFIX%\bin\MoaHeif.dll" /IMPLIB:"%PREFIX%\MoaHeif.lib"
exit /b %errorlevel%
