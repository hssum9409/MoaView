@echo off
setlocal
set "VSLANG=1033"
set "PATH=%ProgramFiles(x86)%\Microsoft Visual Studio\Installer;%PATH%"
call "%MOA_VCVARS%" >nul
if errorlevel 1 exit /b 1
set "PATH=%MOA_BUILD_TOOLS%\python\Scripts;%MOA_BUILD_TOOLS%\nasm-2.16.03;%PATH%"
set "OPTIONS=-G Ninja -DCMAKE_BUILD_TYPE=Release -DCMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded"
cmake -S .tools\libjpeg-turbo-3.2.1 -B .tools\raw-jpeg %OPTIONS% -DENABLE_STATIC=ON -DENABLE_SHARED=OFF -DWITH_TURBOJPEG=OFF -DWITH_TOOLS=OFF -DWITH_TESTS=OFF -DWITH_CRT_DLL=OFF
if errorlevel 1 exit /b 1
cmake --build .tools\raw-jpeg -j 4 --target jpeg-static
if errorlevel 1 exit /b 1
cmake -S tools\raw -B .tools\raw-shared-build %OPTIONS%
if errorlevel 1 exit /b 1
cmake --build .tools\raw-shared-build -j 4 --target %1
exit /b %errorlevel%
