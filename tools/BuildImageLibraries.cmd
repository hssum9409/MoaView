@echo off
setlocal
set "PREFIX=%CD%\.tools\imaging"
set "OPTIONS=-G Ninja -DCMAKE_BUILD_TYPE=Release -DCMAKE_MSVC_RUNTIME_LIBRARY=MultiThreaded"
rem Let CMake append the MSVC defaults (including /EHsc) to CXXFLAGS.
rem Clear the old cache override and fail the build if C++ unwinding is disabled.
set "CXXFLAGS=/utf-8 /we4530"
cmake -S .tools\libde265-1.1.3 -B .tools\de-build -UCMAKE_CXX_FLAGS %OPTIONS% -DCMAKE_INSTALL_PREFIX="%PREFIX%" -DBUILD_SHARED_LIBS=ON -DENABLE_SDL=OFF -DENABLE_DECODER=OFF -DENABLE_ENCODER=OFF -DENABLE_AVX512=OFF
if errorlevel 1 exit /b 1
cmake --build .tools\de-build --target install -j 4
if errorlevel 1 exit /b 1
cmake -S .tools\libheif-1.23.7 -B .tools\heif-build -UCMAKE_CXX_FLAGS %OPTIONS% -DCMAKE_PREFIX_PATH="%PREFIX%" -DCMAKE_INSTALL_PREFIX="%PREFIX%" -DBUILD_SHARED_LIBS=ON -DENABLE_PLUGIN_LOADING=OFF -DWITH_LIBDE265=ON -DWITH_LIBDE265_PLUGIN=OFF -DWITH_X265=OFF -DWITH_X264=OFF -DWITH_OpenH264_DECODER=OFF -DWITH_AOM_DECODER=OFF -DWITH_AOM_ENCODER=OFF -DWITH_LIBSHARPYUV=OFF -DWITH_EXAMPLES=OFF -DWITH_GDK_PIXBUF=OFF -DBUILD_DOCUMENTATION=OFF -DBUILD_TESTING=OFF -DWITH_HEADER_COMPRESSION=OFF
if errorlevel 1 exit /b 1
cmake --build .tools\heif-build --target install -j 4
if errorlevel 1 exit /b 1
cmake -S .tools\Little-CMS-lcms2.20 -B .tools\lcms-build %OPTIONS% -DCMAKE_INSTALL_PREFIX="%PREFIX%" -DLCMS2_BUILD_SHARED=OFF -DLCMS2_BUILD_STATIC=ON -DLCMS2_BUILD_TOOLS=OFF -DLCMS2_BUILD_TESTS=OFF
if errorlevel 1 exit /b 1
cmake --build .tools\lcms-build --target install -j 4
exit /b %errorlevel%
