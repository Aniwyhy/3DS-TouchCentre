/* Just enough of libctru to compile ui.c on a desktop for previews. */
#pragma once
#include <stdbool.h>
#include <stdint.h>
typedef uint8_t u8;
typedef uint32_t u32;
#define GFX_TOP 0
#define GFX_BOTTOM 1
#define GFX_LEFT 0
static inline void gfxInitDefault(void) {}
static inline void gfxExit(void) {}
