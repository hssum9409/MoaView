// Fallback for MSVC C17 toolchains with a pre-2021 Windows SDK.
// Searched after the compiler and SDK headers when building FFmpeg.
#pragma once
#ifndef __cplusplus
#define alignas _Alignas
#define alignof _Alignof
#define __alignas_is_defined 1
#define __alignof_is_defined 1
#endif
