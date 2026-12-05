/*
 * Prints the draw calls for every screen of the console app.
 *   gcc -I3ds/preview/stubs -I3ds/source 3ds/preview/preview.c -o preview && ./preview > screens.txt
 */
#include "../source/ui.c"

static void scene(const char *name, const char *title, const char *detail, const char *help,
                  bool connected, View view, int pressed)
{
    static const char *labels[DECK_BUTTONS] = { "Copy", "Paste", "Undo", "Switch app", "Cut", "Redo",
                                                "Save", "Select all", "Play/Pause", "Vol -", "Vol +", "Mute" };
    static const unsigned int colors[DECK_BUTTONS] = { 0x2FA8E0, 0x2FA8E0, 0xF59B23, 0x8E6CC9, 0x2FA8E0, 0xF59B23,
                                                       0x6CC04A, 0x6CC04A, 0xFFFFFF, 0xFFFFFF, 0xFFFFFF, 0xFFFFFF };
    DeckButton deck[DECK_BUTTONS];
    for (int i = 0; i < DECK_BUTTONS; i++) {
        snprintf(deck[i].label, sizeof(deck[i].label), "%s", labels[i]);
        deck[i].rgb = colors[i];
    }
    printf("scene %s\n", name);
    uiDraw(title, detail, help, connected, view, deck, pressed);
}

int main(void)
{
    uiInit();
    scene("searching", "Searching...", "Open the companion app on your computer",
          "X: enter IP address    START: quit", false, VIEW_PAD, -1);
    scene("trackpad", "Connected", "DESKTOP-PC", "Hold START + SELECT to quit", true, VIEW_PAD, VBUTTON_LEFT_CLICK);
    scene("deck", "Connected", "DESKTOP-PC", "Hold START + SELECT to quit", true, VIEW_DECK, 1);
    scene("controller", "Controller mode", "DESKTOP-PC", "Hold START + SELECT for 2 seconds to quit",
          true, VIEW_GAME, VBUTTON_RT);
    uiExit();
    return 0;
}
