#include "ui.h"

#include <3ds.h>
#include <citro2d.h>
#include <string.h>

#define SCREEN_W 320
#define QUICK_H 40
#define BAR_Y 200
#define BAR_H 40
#define SCROLL_X 284
#define DECK_COLS 4
#define DECK_ROWS 3
#define CELL_W (SCREEN_W / DECK_COLS)
#define GAME_TOP_H 52
#define GAME_SIDE_W 60

static C3D_RenderTarget *top;
static C3D_RenderTarget *bottom;
static C2D_TextBuf textBuf;

bool uiInit(void)
{
    gfxInitDefault();
    if (!C3D_Init(C3D_DEFAULT_CMDBUF_SIZE)) return false;
    if (!C2D_Init(C2D_DEFAULT_MAX_OBJECTS)) return false;
    C2D_Prepare();
    top = C2D_CreateScreenTarget(GFX_TOP, GFX_LEFT);
    bottom = C2D_CreateScreenTarget(GFX_BOTTOM, GFX_LEFT);
    textBuf = C2D_TextBufNew(4096);
    return top && bottom && textBuf;
}

void uiExit(void)
{
    if (textBuf) C2D_TextBufDelete(textBuf);
    C2D_Fini();
    C3D_Fini();
    gfxExit();
}

/* Cell edges, so the three deck rows fill exactly BAR_Y pixels. */
static int deckRowY(int row)
{
    return row * BAR_Y / DECK_ROWS;
}

/* Left to right along the top of the controller screen. */
static const int gameTop[] = { VBUTTON_LT, VBUTTON_LB, VBUTTON_GUIDE, VBUTTON_RB, VBUTTON_RT };
static const char *gameTopNames[] = { "LT", "LB", "Guide", "RB", "RT" };
#define GAME_TOP_COUNT 5

Hit uiHitTest(View view, int x, int y)
{
    Hit hit = { HIT_NONE, -1 };
    if (view == VIEW_GAME) {
        if (y >= BAR_Y) {
            hit.kind = HIT_SWITCH_VIEW;
            hit.id = VIEW_PAD;
        } else if (y < GAME_TOP_H) {
            hit.kind = HIT_BUTTON;
            hit.id = gameTop[x * GAME_TOP_COUNT / SCREEN_W];
        } else if (x < GAME_SIDE_W) {
            hit.kind = HIT_BUTTON;
            hit.id = VBUTTON_L3;
        } else if (x >= SCREEN_W - GAME_SIDE_W) {
            hit.kind = HIT_BUTTON;
            hit.id = VBUTTON_R3;
        } else {
            hit.kind = HIT_STICK;
        }
        return hit;
    }

    if (view == VIEW_DECK) {
        if (y >= BAR_Y) {
            hit.kind = HIT_SWITCH_VIEW;
            hit.id = x < SCREEN_W / 2 ? VIEW_PAD : VIEW_GAME;
        } else {
            int row = y * DECK_ROWS / BAR_Y;
            hit.kind = HIT_BUTTON;
            hit.id = row * DECK_COLS + x / CELL_W;
        }
        return hit;
    }

    if (y < QUICK_H) {
        hit.kind = HIT_BUTTON;
        hit.id = x / CELL_W;
    } else if (y >= BAR_Y) {
        if (x < 130) {
            hit.kind = HIT_BUTTON;
            hit.id = VBUTTON_LEFT_CLICK;
        } else if (x >= 190) {
            hit.kind = HIT_BUTTON;
            hit.id = VBUTTON_RIGHT_CLICK;
        } else {
            hit.kind = HIT_SWITCH_VIEW;
            hit.id = VIEW_DECK;
        }
    } else {
        hit.kind = x >= SCROLL_X ? HIT_SCROLL : HIT_PAD;
    }
    return hit;
}

/* ----- Look: light, glossy and rounded ----- */

#define RGB(hex) C2D_Color32(((hex) >> 16) & 0xFF, ((hex) >> 8) & 0xFF, (hex) & 0xFF, 0xFF)

#define INK 0x454B55
#define MUTED 0x858D99
#define ACCENT 0x1AAFE0
#define ACCENT_SOFT 0xCDEFFA
#define SHADOW 0xBCC5D1
#define EDGE 0xCDD5DF
#define PANEL 0xFFFFFF
#define SKY_TOP 0xF8FAFC
#define SKY_BOTTOM 0xDAE2EB

/* Shapes share one depth and are drawn back to front; text sits above them. */
#define SHAPE_Z 0.4f
#define TEXT_Z 0.5f

static void roundRect(float x, float y, float w, float h, float r, u32 color)
{
    if (r > w / 2) r = w / 2;
    if (r > h / 2) r = h / 2;
    C2D_DrawRectSolid(x + r, y, SHAPE_Z, w - 2 * r, h, color);
    C2D_DrawRectSolid(x, y + r, SHAPE_Z, w, h - 2 * r, color);
    C2D_DrawCircleSolid(x + r, y + r, SHAPE_Z, r, color);
    C2D_DrawCircleSolid(x + w - r, y + r, SHAPE_Z, r, color);
    C2D_DrawCircleSolid(x + r, y + h - r, SHAPE_Z, r, color);
    C2D_DrawCircleSolid(x + w - r, y + h - r, SHAPE_Z, r, color);
}

/* A raised white (or coloured) surface with a drop shadow and a thin edge. */
static void surface(float x, float y, float w, float h, float r, u32 edge, u32 face)
{
    roundRect(x, y + 3, w, h, r, RGB(SHADOW));
    roundRect(x, y, w, h, r, edge);
    roundRect(x + 1, y + 1, w - 2, h - 2, r - 1, face);
}

static float textWidth(const char *text, float scale, C2D_Text *parsed)
{
    float width = 0, height = 0;
    C2D_TextParse(parsed, textBuf, text);
    C2D_TextOptimize(parsed);
    C2D_TextGetDimensions(parsed, scale, scale, &width, &height);
    return width;
}

/* Centred on cx, squeezed horizontally if wider than maxWidth. */
static void drawText(const char *text, float cx, float y, float scale, u32 color, float maxWidth)
{
    C2D_Text t;
    float width = textWidth(text, scale, &t);
    float sx = width > maxWidth ? scale * maxWidth / width : scale;
    float shown = width > maxWidth ? maxWidth : width;
    C2D_DrawText(&t, C2D_WithColor, cx - shown / 2, y, TEXT_Z, sx, scale, color);
}

static unsigned int mix(unsigned int a, unsigned int b, int percentB)
{
    unsigned int result = 0;
    for (int shift = 0; shift <= 16; shift += 8) {
        int ca = (a >> shift) & 0xFF, cb = (b >> shift) & 0xFF;
        result |= (unsigned int)((ca * (100 - percentB) + cb * percentB) / 100) << shift;
    }
    return result;
}

/* A glossy tile filling the cell (x, y, w, h), leaving room for its shadow. */
static void drawKey(float x, float y, float w, float h, const char *label, unsigned int rgb, bool pressed)
{
    float left = x + 3, top_ = y + 3, width = w - 6, height = h - 8;
    float r = height / 2 < 10 ? height / 2 : 10;

    /* Pressed tiles sink and get a blue halo. */
    if (pressed) {
        top_ += 2;
        roundRect(left - 3, top_ - 3, width + 6, height + 6, r + 3, RGB(ACCENT));
    } else {
        roundRect(left, top_ + 3, width, height, r, RGB(SHADOW));
    }

    bool white = rgb == PANEL;
    unsigned int base = white ? 0xEEF1F5 : rgb;
    unsigned int shine = white ? PANEL : mix(rgb, PANEL, 32);
    roundRect(left, top_, width, height, r, RGB(mix(rgb, 0x5A6675, white ? 28 : 18)));
    roundRect(left + 1, top_ + 1, width - 2, height - 2, r - 1, RGB(base));
    roundRect(left + 2, top_ + 2, width - 4, height * 0.48f, r - 2, RGB(shine));

    /* Dark text on pale tiles, white on strong colours. */
    int luma = ((rgb >> 16) & 0xFF) * 299 + ((rgb >> 8) & 0xFF) * 587 + (rgb & 0xFF) * 114;
    drawText(label, left + width / 2, top_ + height / 2 - 8, 0.5f, RGB(luma > 175000 ? INK : PANEL), width - 8);
}

static void background(float width, float height)
{
    C2D_DrawRectangle(0, 0, SHAPE_Z, width, height, RGB(SKY_TOP), RGB(SKY_TOP), RGB(SKY_BOTTOM), RGB(SKY_BOTTOM));
}

/* The white shelf along the bottom of the touchscreen. */
static void shelf(void)
{
    C2D_DrawRectSolid(0, BAR_Y, SHAPE_Z, SCREEN_W, BAR_H, RGB(PANEL));
    C2D_DrawRectSolid(0, BAR_Y, SHAPE_Z, SCREEN_W, 1, RGB(EDGE));
}

static void drawGame(int pressedId)
{
    for (int i = 0; i < GAME_TOP_COUNT; i++)
        drawKey(i * SCREEN_W / GAME_TOP_COUNT, 0, SCREEN_W / GAME_TOP_COUNT, GAME_TOP_H,
                gameTopNames[i], gameTop[i] == VBUTTON_GUIDE ? ACCENT : PANEL, pressedId == gameTop[i]);

    drawKey(0, GAME_TOP_H, GAME_SIDE_W, BAR_Y - GAME_TOP_H, "L3", PANEL, pressedId == VBUTTON_L3);
    drawKey(SCREEN_W - GAME_SIDE_W, GAME_TOP_H, GAME_SIDE_W, BAR_Y - GAME_TOP_H, "R3", PANEL,
            pressedId == VBUTTON_R3);

    surface(GAME_SIDE_W + 4, GAME_TOP_H + 3, SCREEN_W - 2 * GAME_SIDE_W - 8, BAR_Y - GAME_TOP_H - 9, 14,
            RGB(EDGE), RGB(PANEL));
    float cx = SCREEN_W / 2, cy = (GAME_TOP_H + BAR_Y) / 2;
    C2D_DrawCircleSolid(cx, cy, SHAPE_Z, 55, RGB(ACCENT_SOFT));
    C2D_DrawCircleSolid(cx, cy, SHAPE_Z, 50, RGB(0xF4F8FB));
    C2D_DrawCircleSolid(cx, cy + 3, SHAPE_Z, 25, RGB(SHADOW));
    C2D_DrawCircleSolid(cx, cy, SHAPE_Z, 25, RGB(ACCENT));
    C2D_DrawCircleSolid(cx, cy - 6, SHAPE_Z, 15, RGB(0x5CCBEE));
    drawText("Right stick", cx, cy + 34, 0.4f, RGB(MUTED), 120);

    shelf();
    drawKey(40, BAR_Y, SCREEN_W - 80, BAR_H, "Exit controller mode", PANEL, false);
}

static void drawPad(const DeckButton *deck, int pressedId)
{
    for (int i = 0; i < DECK_COLS; i++)
        drawKey(i * CELL_W, 0, CELL_W, QUICK_H, deck[i].label, deck[i].rgb, pressedId == i);

    surface(4, QUICK_H + 3, SCROLL_X - 8, BAR_Y - QUICK_H - 9, 14, RGB(0x9ADBF2), RGB(PANEL));
    for (int y = QUICK_H + 26; y < BAR_Y - 16; y += 24)
        for (int x = 28; x < SCROLL_X - 20; x += 25)
            C2D_DrawCircleSolid(x, y, SHAPE_Z, 1.5f, RGB(0xDCE5EC));

    /* Scroll strip: a recessed track with arrows and grip lines. */
    float sx = SCROLL_X + 3, sw = SCREEN_W - SCROLL_X - 6, mid = sx + sw / 2;
    roundRect(sx, QUICK_H + 3, sw, BAR_Y - QUICK_H - 6, sw / 2, RGB(EDGE));
    roundRect(sx + 1, QUICK_H + 4, sw - 2, BAR_Y - QUICK_H - 8, sw / 2 - 1, RGB(0xE9EEF3));
    C2D_DrawTriangle(mid, QUICK_H + 13, RGB(ACCENT), mid - 7, QUICK_H + 23, RGB(ACCENT),
                     mid + 7, QUICK_H + 23, RGB(ACCENT), SHAPE_Z);
    C2D_DrawTriangle(mid, BAR_Y - 13, RGB(ACCENT), mid - 7, BAR_Y - 23, RGB(ACCENT),
                     mid + 7, BAR_Y - 23, RGB(ACCENT), SHAPE_Z);
    for (int y = (QUICK_H + BAR_Y) / 2 - 10; y <= (QUICK_H + BAR_Y) / 2 + 10; y += 10)
        roundRect(mid - 7, y - 1, 14, 3, 1, RGB(SHADOW));

    shelf();
    drawKey(0, BAR_Y, 130, BAR_H, "Left click", PANEL, pressedId == VBUTTON_LEFT_CLICK);
    drawKey(130, BAR_Y, 60, BAR_H, "Deck", ACCENT, false);
    drawKey(190, BAR_Y, 130, BAR_H, "Right click", PANEL, pressedId == VBUTTON_RIGHT_CLICK);
}

static void drawBottom(View view, const DeckButton *deck, int pressedId)
{
    if (view == VIEW_GAME) {
        drawGame(pressedId);
    } else if (view == VIEW_DECK) {
        for (int i = 0; i < DECK_BUTTONS; i++) {
            int row = i / DECK_COLS, col = i % DECK_COLS;
            drawKey(col * CELL_W, deckRowY(row), CELL_W, deckRowY(row + 1) - deckRowY(row),
                    deck[i].label, deck[i].rgb, pressedId == i);
        }
        shelf();
        drawKey(0, BAR_Y, SCREEN_W / 2, BAR_H, "Trackpad", PANEL, false);
        drawKey(SCREEN_W / 2, BAR_Y, SCREEN_W / 2, BAR_H, "Controller", 0x6CC04A, false);
    } else {
        drawPad(deck, pressedId);
    }
}

static void drawTop(const char *title, const char *detail, const char *help, bool connected)
{
    background(400, 240);

    C2D_DrawRectSolid(0, 0, SHAPE_Z, 400, 44, RGB(PANEL));
    C2D_DrawRectSolid(0, 44, SHAPE_Z, 400, 2, RGB(ACCENT));
    drawText("3DS TouchCentre", 200, 10, 0.8f, RGB(INK), 380);

    surface(24, 66, 352, 106, 18, RGB(EDGE), RGB(PANEL));

    /* A status light beside the title: green when connected, orange otherwise. */
    C2D_Text measured;
    float width = textWidth(title, 0.75f, &measured);
    if (width > 290) width = 290;
    unsigned int light = connected ? 0x6CC04A : 0xF59B23;
    C2D_DrawCircleSolid(200 - width / 2 - 16, 100, SHAPE_Z, 8, RGB(mix(light, PANEL, 55)));
    C2D_DrawCircleSolid(200 - width / 2 - 16, 100, SHAPE_Z, 5, RGB(light));
    drawText(title, 200 + 4, 88, 0.75f, RGB(INK), 290);
    drawText(detail, 200, 130, 0.52f, RGB(MUTED), 330);

    surface(12, 194, 376, 30, 15, RGB(EDGE), RGB(PANEL));
    drawText(help, 200, 201, 0.47f, RGB(MUTED), 356);
}

void uiDraw(const char *title, const char *detail, const char *help,
            bool connected, View view, const DeckButton *deck, int pressedId)
{
    C3D_FrameBegin(C3D_FRAME_SYNCDRAW);
    C2D_TextBufClear(textBuf);

    C2D_TargetClear(top, RGB(SKY_TOP));
    C2D_SceneBegin(top);
    drawTop(title, detail, help, connected);

    C2D_TargetClear(bottom, RGB(SKY_TOP));
    C2D_SceneBegin(bottom);
    background(SCREEN_W, 240);
    if (connected) {
        drawBottom(view, deck, pressedId);
    } else {
        surface(40, 86, 240, 66, 18, RGB(EDGE), RGB(PANEL));
        drawText("Not connected", 160, 110, 0.6f, RGB(MUTED), 220);
    }

    C3D_FrameEnd(0);
}
