#pragma once

#include <stdbool.h>

#define DECK_BUTTONS 12
#define LABEL_MAX 64

#define VBUTTON_LEFT_CLICK 100
#define VBUTTON_RIGHT_CLICK 101

/* Controller screen buttons, ids in the order the computer expects. */
#define VBUTTON_LT 200
#define VBUTTON_RT 201
#define VBUTTON_LB 202
#define VBUTTON_RB 203
#define VBUTTON_L3 204
#define VBUTTON_R3 205
#define VBUTTON_GUIDE 206

typedef struct {
    char label[LABEL_MAX];
    unsigned int rgb;
} DeckButton;

typedef enum { VIEW_PAD, VIEW_DECK, VIEW_GAME } View;

typedef enum {
    HIT_NONE,
    HIT_PAD,
    HIT_SCROLL,
    HIT_BUTTON, /* id holds the on-screen button */
    HIT_SWITCH_VIEW, /* id holds the View to switch to */
    HIT_STICK        /* the right stick of the controller screen */
} HitKind;

typedef struct {
    HitKind kind;
    int id;
} Hit;

bool uiInit(void);
void uiExit(void);
Hit uiHitTest(View view, int x, int y);
/* Draws both screens. When connected is false the bottom screen stays idle. */
void uiDraw(const char *title, const char *detail, const char *help,
            bool connected, View view, const DeckButton *deck, int pressedId);
