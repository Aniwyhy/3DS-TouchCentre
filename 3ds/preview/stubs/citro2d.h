/*
 * A stand-in for citro2d that prints each draw call, one per line, so a desktop
 * can render what the console would show. Text metrics are only approximate.
 */
#pragma once
#include <3ds.h>
#include <stdio.h>
#include <string.h>

typedef int C3D_RenderTarget;
typedef int C2D_TextBuf_s;
typedef C2D_TextBuf_s *C2D_TextBuf;
typedef struct { char text[128]; } C2D_Text;

#define C3D_DEFAULT_CMDBUF_SIZE 0
#define C2D_DEFAULT_MAX_OBJECTS 0
#define C3D_FRAME_SYNCDRAW 0
#define C2D_WithColor 0
#define C2D_Color32(r, g, b, a) (((u32)(r) << 16) | ((u32)(g) << 8) | (u32)(b))

static C3D_RenderTarget previewTargets[2];
static C2D_TextBuf_s previewTextBuf;

static inline bool C3D_Init(int size) { (void)size; return true; }
static inline void C3D_Fini(void) {}
static inline bool C2D_Init(int objects) { (void)objects; return true; }
static inline void C2D_Fini(void) {}
static inline void C2D_Prepare(void) {}
static inline C3D_RenderTarget *C2D_CreateScreenTarget(int screen, int side) { (void)side; return &previewTargets[screen]; }
static inline C2D_TextBuf C2D_TextBufNew(int glyphs) { (void)glyphs; return &previewTextBuf; }
static inline void C2D_TextBufDelete(C2D_TextBuf buf) { (void)buf; }
static inline void C2D_TextBufClear(C2D_TextBuf buf) { (void)buf; }
static inline void C3D_FrameBegin(int flags) { (void)flags; }
static inline void C3D_FrameEnd(int flags) { (void)flags; }
static inline void C2D_TargetClear(C3D_RenderTarget *t, u32 color) { (void)t; (void)color; }
static inline void C2D_SceneBegin(C3D_RenderTarget *t) { printf("screen %d\n", (int)(t - previewTargets)); }

static inline void C2D_DrawRectSolid(float x, float y, float z, float w, float h, u32 c)
{
    (void)z;
    printf("rect %g %g %g %g %06x %06x\n", x, y, w, h, c, c);
}

static inline void C2D_DrawRectangle(float x, float y, float z, float w, float h, u32 tl, u32 tr, u32 bl, u32 br)
{
    (void)z; (void)tr; (void)br;
    printf("rect %g %g %g %g %06x %06x\n", x, y, w, h, tl, bl);
}

static inline void C2D_DrawCircleSolid(float x, float y, float z, float r, u32 c)
{
    (void)z;
    printf("circle %g %g %g %06x\n", x, y, r, c);
}

static inline void C2D_DrawTriangle(float x0, float y0, u32 c0, float x1, float y1, u32 c1,
                                    float x2, float y2, u32 c2, float z)
{
    (void)c1; (void)c2; (void)z;
    printf("triangle %g %g %g %g %g %g %06x\n", x0, y0, x1, y1, x2, y2, c0);
}

static inline void C2D_TextParse(C2D_Text *t, C2D_TextBuf buf, const char *text)
{
    (void)buf;
    snprintf(t->text, sizeof(t->text), "%s", text);
}

static inline void C2D_TextOptimize(C2D_Text *t) { (void)t; }

static inline void C2D_TextGetDimensions(const C2D_Text *t, float sx, float sy, float *w, float *h)
{
    *w = strlen(t->text) * 15.0f * sx;
    *h = 30.0f * sy;
}

static inline void C2D_DrawText(const C2D_Text *t, int flags, float x, float y, float z, float sx, float sy, u32 c)
{
    (void)flags; (void)z;
    float w, h;
    C2D_TextGetDimensions(t, sx, sy, &w, &h);
    printf("text %g %g %g %g %06x %s\n", x, y, w, h, c, t->text);
}
