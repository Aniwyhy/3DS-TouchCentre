#pragma once

#include <stdbool.h>

#define DECK_BUTTONS 12
#define LABEL_MAX 64

#define VBUTTON_LEFT_CLICK 100
#define VBUTTON_RIGHT_CLICK 101

typedef struct {
    char label[LABEL_MAX];
    unsigned int rgb;
} DeckButton;

typedef enum { VIEW_PAD, VIEW_DECK } View;

typedef enum {
    HIT_NONE,
    HIT_PAD,
    HIT_SCROLL,
    HIT_BUTTON, /* id holds the on-screen button */
    HIT_SWITCH_VIEW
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
