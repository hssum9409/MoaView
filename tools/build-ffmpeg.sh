#!/bin/sh
# Git for Windows + the pinned MSYS make. Keep all build artifacts private to this checkout.
set -eu
mkdir -p .tools/ffbuild
cd .tools/ffbuild
export PATH="$(cygpath -u "$VCToolsInstallDir")bin/Hostx64/x64:$PATH"
if [ ! -f ffbuild/config.mak ] || [ ../../tools/build-ffmpeg.sh -nt ffbuild/config.mak ]; then
    cp ../libavif-1.4.2/ext/dav1d/build/src/libdav1d.a dav1d.lib
    # Let configure check and link the same static, MSVC-built dav1d as libavif.
    cat >dav1d-pkg.sh <<'EOF'
#!/bin/sh
case "$*" in
    --version) echo 1.0 ;;
    "--exists --print-errors dav1d >= 1.0.0") test -e dav1d.lib ;;
    "--cflags dav1d") echo -I../libavif-1.4.2/ext/dav1d/include ;;
    "--variable=includedir dav1d") echo ../libavif-1.4.2/ext/dav1d/include ;;
    "--libs dav1d") echo -ldav1d ;;
    *) exit 1 ;;
esac
EOF
    chmod +x dav1d-pkg.sh
    bash ../ffmpeg-8.1.4/configure --arch=x86_64 --target-os=win64 --toolchain=msvc \
        --prefix=../ffreader --pkg-config=./dav1d-pkg.sh --extra-cflags=-MT \
        --disable-static --enable-shared --disable-everything --disable-network \
        --disable-autodetect --disable-programs --disable-doc --disable-debug \
        --disable-avdevice --disable-avfilter --disable-swresample --enable-swscale \
        --enable-libdav1d --enable-protocol=file \
        --enable-demuxer=mov,matroska,avi,asf,mpegts,mpegvideo,mpegps,h264,hevc,flv,ivf \
        --enable-parser=h264,hevc,mpeg4video,mpegvideo,mjpeg,vp8,vp9,av1,vc1,h263 \
        --enable-decoder=h264,hevc,vp8,vp9,libdav1d,mpeg4,mpeg1video,mpeg2video,mjpeg,wmv1,wmv2,wmv3,vc1,h263,prores,dvvideo,rawvideo,ffv1,msmpeg4v1,msmpeg4v2,msmpeg4v3,flv
fi
make -j4 install
