// Fixed-width C boundary. libavif and dav1d are linked privately into this DLL.
#include <avif/avif.h>
#include <stdint.h>
#include <string.h>

#define MOA __declspec(dllexport)
typedef struct {
    int width, height, depth, frames, plays, rotation, mirror;
    int left, top, cropWidth, cropHeight, transfer, primaries, iccSize;
} MoaInfo;

// The caller keeps the compressed input pinned until moa_close.
MOA avifDecoder *moa_open(const uint8_t *data, size_t length, MoaInfo *info)
{
    avifDecoder *d = avifDecoderCreate();
    if (!d) return NULL;
    d->maxThreads = 4;
    d->imageSizeLimit = 100000000;
    d->imageDimensionLimit = 64000;
    d->imageCountLimit = 12000;
    d->ignoreXMP = AVIF_TRUE;
    if (avifDecoderSetIOMemory(d, data, length) != AVIF_RESULT_OK ||
        avifDecoderParse(d) != AVIF_RESULT_OK || !d->image || d->imageCount < 1) {
        avifDecoderDestroy(d);
        return NULL;
    }
    const avifImage *image = d->image;
    info->width = (int)image->width;
    info->height = (int)image->height;
    info->depth = (int)image->depth;
    info->frames = d->imageCount;
    info->plays = d->repetitionCount < 0 ? 0 :
                  d->repetitionCount < INT32_MAX ? d->repetitionCount + 1 : INT32_MAX;
    info->rotation = image->transformFlags & AVIF_TRANSFORM_IROT ? (4 - image->irot.angle) % 4 : 0;
    info->mirror = image->transformFlags & AVIF_TRANSFORM_IMIR ? (image->imir.axis ? 1 : 2) : 0;
    info->transfer = image->transferCharacteristics;
    info->primaries = image->colorPrimaries;
    info->iccSize = image->icc.size <= 4194304 ? (int)image->icc.size : 0;
    avifCropRect crop = {0, 0, image->width, image->height};
    if ((image->transformFlags & AVIF_TRANSFORM_CLAP) &&
        !avifCropRectFromCleanApertureBox(&crop, &image->clap, image->width, image->height, NULL)) {
        avifDecoderDestroy(d);
        return NULL;
    }
    info->left = (int)crop.x;
    info->top = (int)crop.y;
    info->cropWidth = (int)crop.width;
    info->cropHeight = (int)crop.height;
    return d;
}

MOA int moa_avif_profile(avifDecoder *d, uint8_t *profile, size_t size)
{
    if (!d || !d->image || !profile || !size || d->image->icc.size != size) return 0;
    memcpy(profile,d->image->icc.data,size);
    return 1;
}

MOA int moa_read(avifDecoder *d, uint32_t index, uint8_t *output, int width, int height,
                 size_t capacity, double *seconds, int high)
{
    const uint32_t step = high ? 8 : 4;
    if (!d || !output || width <= 0 || height <= 0 || (uint64_t)width*height*step > capacity) return 0;
    if (avifDecoderNthImage(d, index) != AVIF_RESULT_OK ||
        d->image->width != (uint32_t)width || d->image->height != (uint32_t)height) return 0;
    avifRGBImage rgb;
    avifRGBImageSetDefaults(&rgb, d->image);
    rgb.depth = high ? 16 : 8;
    rgb.format = high ? AVIF_RGB_FORMAT_RGBA : AVIF_RGB_FORMAT_BGRA;
    rgb.pixels = output;
    rgb.rowBytes = (uint32_t)width * step;
    rgb.maxThreads = 4;
    *seconds = d->imageTiming.duration;
    return avifImageYUVToRGB(d->image, &rgb) == AVIF_RESULT_OK;
}

MOA void moa_close(avifDecoder *d)
{
    if (d) avifDecoderDestroy(d);
}
