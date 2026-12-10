/* SPDX-License-Identifier: GPL-3.0-only */

#define ZSTDLIB_VISIBILITY __attribute__((visibility("hidden")))
#include "zstddeclib.c"

/* The caller provides the only output buffer. Return success only when one
 * complete, dictionary-free ZBIC frame writes exactly its expected size. */
__attribute__((visibility("default")))
int ryujinx_zbic_decompress(const void* source, size_t sourceSize,
                           void* destination, size_t destinationSize)
{
    if (sourceSize < 4 || MEM_readLE32(source) != ZSTD_MAGICNUMBER ||
        ZSTD_findFrameCompressedSize(source, sourceSize) != sourceSize ||
        ZSTD_getDictID_fromFrame(source, sourceSize) != 0) {
        return 0;
    }

    unsigned long long frameSize = ZSTD_getFrameContentSize(source, sourceSize);
    if (frameSize != ZSTD_CONTENTSIZE_UNKNOWN && frameSize != destinationSize) {
        return 0;
    }

    size_t written = ZSTD_decompress(destination, destinationSize, source, sourceSize);
    return !ZSTD_isError(written) && written == destinationSize;
}
