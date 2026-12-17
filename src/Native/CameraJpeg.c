// Casio QV stores the three component scans and quantizers separately.
// libjpeg-turbo supplies the default JPEG Huffman tables for abbreviated streams.
#include <stdio.h>
#include <setjmp.h>
#include <jpeglib.h>

static void stop_read(j_common_ptr jpeg)
{
    longjmp(*(jmp_buf*)jpeg->client_data, 1);
}

__declspec(dllexport) int MoaRaw_CameraJpeg(unsigned char* bytes, int length,
                                           unsigned char* bgra, int capacity)
{
    struct jpeg_decompress_struct jpeg = {0};
    struct jpeg_error_mgr error;
    jmp_buf recover;
    if (!bytes || length < 32 || !bgra || capacity != 480 * 240 * 4) return 0;
    jpeg.client_data = &recover;
    jpeg.err = jpeg_std_error(&error);
    error.error_exit = stop_read;
    if (setjmp(recover)) {
        jpeg_destroy_decompress(&jpeg);
        return 0;
    }
    jpeg_create_decompress(&jpeg);
    jpeg_mem_src(&jpeg, bytes, length);
    int ok = jpeg_read_header(&jpeg, TRUE) == JPEG_HEADER_OK && jpeg.image_width == 480 &&
        jpeg.image_height == 240 && jpeg.num_components == 3;
    if (ok) {
        jpeg.out_color_space = JCS_EXT_BGRA;
        ok = jpeg_start_decompress(&jpeg) && jpeg.output_width == 480 &&
            jpeg.output_height == 240 && jpeg.output_components == 4;
    }
    while (ok && jpeg.output_scanline < jpeg.output_height) {
        unsigned char* row = bgra + 480 * 4 * jpeg.output_scanline;
        ok = jpeg_read_scanlines(&jpeg, &row, 1) == 1;
    }
    ok = ok && jpeg_finish_decompress(&jpeg) && !jpeg.err->num_warnings;
    jpeg_destroy_decompress(&jpeg);
    return ok;
}
