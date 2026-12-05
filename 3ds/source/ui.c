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
#define GAME_COLOR 0x3A4250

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

static void drawText(const char *text, float cx, float y, float scale, u32 color, float maxWidth)
{
    C2D_Text t;
    float width = 0, height = 0;
    C2D_TextParse(&t, textBuf, text);
    C2D_TextOptimize(&t);
    C2D_TextGetDimensions(&t, scale, scale, &width, &height);
    float sx = width > maxWidth ? scale * maxWidth / width : scale;
    float shown = width > maxWidth ? maxWidth : width;
    C2D_DrawText(&t, C2D_WithColor, cx - shown / 2, y, 0.5f, sx, scale, color);
}

static void drawKey(float x, float y, float w, float h, const char *label, unsigned int rgb, bool pressed)
{
    u8 r = (rgb >> 16) & 0xFF, g = (rgb >> 8) & 0xFF, b = rgb & 0xFF;
    if (pressed) {
        r = r + (255 - r) / 2;
        g = g + (255 - g) / 2;
        b = b + (255 - b) / 2;
    }
    C2D_DrawRectSolid(x + 2, y + 2, 0.4f, w - 4, h - 4, C2D_Color32(r, g, b, 0xFF));
    /* Dark text on light buttons, white on dark ones. */
    bool light = r * 299 + g * 587 + b * 114 > 150000;
    u32 textColor = light ? C2D_Color32(0x10, 0x10, 0x10, 0xFF) : C2D_Color32(0xFF, 0xFF, 0xFF, 0xFF);
    drawText(label, x + w / 2, y + h / 2 - 8, 0.5f, textColor, w - 10);
}

static void drawGame(int pressedId)
{
    for (int i = 0; i < GAME_TOP_COUNT; i++)
        drawKey(i * SCREEN_W / GAME_TOP_COUNT, 0, SCREEN_W / GAME_TOP_COUNT, GAME_TOP_H,
                gameTopNames[i], GAME_COLOR, pressedId == gameTop[i]);

    drawKey(0, GAME_TOP_H, GAME_SIDE_W, BAR_Y - GAME_TOP_H, "L3", GAME_COLOR, pressedId == VBUTTON_L3);
    drawKey(SCREEN_W - GAME_SIDE_W, GAME_TOP_H, GAME_SIDE_W, BAR_Y - GAME_TOP_H, "R3", GAME_COLOR,
            pressedId == VBUTTON_R3);
    C2D_DrawRectSolid(GAME_SIDE_W + 2, GAME_TOP_H + 2, 0.4f, SCREEN_W - 2 * GAME_SIDE_W - 4,
                      BAR_Y - GAME_TOP_H - 4, C2D_Color32(0x22, 0x27, 0x30, 0xFF));
    drawText("Right stick", SCREEN_W / 2, (GAME_TOP_H + BAR_Y) / 2 - 8, 0.5f,
             C2D_Color32(0x70, 0x7C, 0x90, 0xFF), 180);
    drawKey(0, BAR_Y, SCREEN_W, BAR_H, "Exit controller mode", 0x303846, false);
}

static void drawBottom(View view, const DeckButton *deck, int pressedId)
{
    if (view == VIEW_GAME) {
        drawGame(pressedId);
        return;
    }

    if (view == VIEW_DECK) {
        for (int i = 0; i < DECK_BUTTONS; i++) {
            int row = i / DECK_COLS, col = i % DECK_COLS;
            drawKey(col * CELL_W, deckRowY(row), CELL_W, deckRowY(row + 1) - deckRowY(row),
                    deck[i].label, deck[i].rgb, pressedId == i);
        }
        drawKey(0, BAR_Y, SCREEN_W / 2, BAR_H, "Trackpad", 0x303846, false);
        drawKey(SCREEN_W / 2, BAR_Y, SCREEN_W / 2, BAR_H, "Controller", 0x2F6B4F, false);
        return;
    }

    for (int i = 0; i < DECK_COLS; i++)
        drawKey(i * CELL_W, 0, CELL_W, QUICK_H, deck[i].label, deck[i].rgb, pressedId == i);

    C2D_DrawRectSolid(2, QUICK_H + 2, 0.4f, SCROLL_X - 4, BAR_Y - QUICK_H - 4, C2D_Color32(0x22, 0x27, 0x30, 0xFF));
    C2D_DrawRectSolid(SCROLL_X, QUICK_H + 2, 0.4f, SCREEN_W - SCROLL_X - 2, BAR_Y - QUICK_H - 4,
                      C2D_Color32(0x2E, 0x35, 0x42, 0xFF));
    for (int y = QUICK_H + 20; y < BAR_Y - 12; y += 16)
        C2D_DrawRectSolid(SCROLL_X + 9, y, 0.45f, 16, 2, C2D_Color32(0x70, 0x7C, 0x90, 0xFF));

    drawKey(0, BAR_Y, 130, BAR_H, "Left click", 0x3A4250, pressedId == VBUTTON_LEFT_CLICK);
    drawKey(130, BAR_Y, 60, BAR_H, "Deck", 0x303846, false);
    drawKey(190, BAR_Y, 130, BAR_H, "Right click", 0x3A4250, pressedId == VBUTTON_RIGHT_CLICK);
}

void uiDraw(const char *title, const char *detail, const char *help,
            bool connected, View view, const DeckButton *deck, int pressedId)
{
    u32 background = C2D_Color32(0x12, 0x15, 0x1B, 0xFF);
    u32 white = C2D_Color32(0xFF, 0xFF, 0xFF, 0xFF);
    u32 muted = C2D_Color32(0x9A, 0xA6, 0xB8, 0xFF);
    u32 accent = connected ? C2D_Color32(0x4C, 0xD9, 0x8A, 0xFF) : C2D_Color32(0xF2, 0xB1, 0x3E, 0xFF);

    C3D_FrameBegin(C3D_FRAME_SYNCDRAW);
    C2D_TextBufClear(textBuf);

    C2D_TargetClear(top, background);
    C2D_SceneBegin(top);
    drawText("3DS TouchCentre", 200, 24, 0.9f, white, 380);
    C2D_DrawRectSolid(150, 62, 0.4f, 100, 3, accent);
    drawText(title, 200, 88, 0.7f, accent, 380);
    drawText(detail, 200, 118, 0.55f, white, 380);
    drawText(help, 200, 196, 0.5f, muted, 390);

    C2D_TargetClear(bottom, background);
    C2D_SceneBegin(bottom);
    if (connected) drawBottom(view, deck, pressedId);
    else drawText("Not connected", 160, 112, 0.6f, muted, 300);

    C3D_FrameEnd(0);
}
