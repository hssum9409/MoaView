// Keep the GoPro SDK C types isolated from LibRaw.
#include "headers.h"

int MoaVc5Decode(void* bytes, size_t size, int gbrg, int depth, void* destination, size_t expected)
{
    vc5_decoder_parameters parameters = {0};
    gpr_buffer input = {bytes, size};
    gpr_buffer output = {0};
    vc5_decoder_parameters_set_default(&parameters);
    parameters.mem_alloc = malloc;
    parameters.mem_free = free;
    if (gbrg)
        parameters.pixel_format = depth == 12 ? VC5_DECODER_PIXEL_FORMAT_GBRG_12 : VC5_DECODER_PIXEL_FORMAT_GBRG_14;
    else
        parameters.pixel_format = depth == 12 ? VC5_DECODER_PIXEL_FORMAT_RGGB_12 : VC5_DECODER_PIXEL_FORMAT_RGGB_14;

    int ok = vc5_decoder_process(&parameters, &input, &output, NULL) == CODEC_ERROR_OKAY &&
        output.buffer && output.size == expected;
    if (ok) memcpy(destination, output.buffer, expected);
    free(output.buffer);
    return ok;
}
