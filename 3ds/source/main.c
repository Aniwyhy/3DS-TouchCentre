/*
 * 3DS TouchCentre: turns the bottom screen into a Wi-Fi trackpad and macro deck.
 * See docs/protocol.md. Gestures and macros are handled by the companion app.
 */
#include <3ds.h>
#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <sys/stat.h>

#include "net.h"
#include "ui.h"

#define CONFIG_PATH "sdmc:/3ds/3ds-touchcentre.cfg"
#define TOKEN_MAX 40

#define DISCOVERY_INTERVAL_MS 1000
#define SAVED_HOST_AFTER_MS 2500
#define LINK_TIMEOUT_MS 5000
#define PING_INTERVAL_MS 1000
#define STICK_DEADZONE 12
#define GAME_DEADZONE 10
#define TOUCH_STICK_RADIUS 45
#define GAME_QUIT_HOLD_MS 1500

typedef enum { STATE_SEARCHING, STATE_CONNECTING, STATE_HANDSHAKE, STATE_CONNECTED, STATE_ERROR } State;

typedef struct {
    char host[TC_HOST_MAX];
    int port;
    char token[TOKEN_MAX];
} Settings;

static State state;
static Settings settings = { "", TC_PORT, "-" };
static Connection conn;
static int discoveryFd = -1;
static DeckButton deck[DECK_BUTTONS];
static View view = VIEW_PAD;
static char pcName[TC_NAME_MAX];
static char errorMessage[128];
static char targetHost[TC_HOST_MAX];
static int targetPort;
static u64 stateSince, lastReceived, lastPing, lastDiscovery;

/* What has already been reported, so only changes are sent. */
static u32 sentMask;
static int sentStick[4];
static Hit activeHit = { HIT_NONE, -1 };
static bool touching;
static int sentX, sentY;
static int stickOriginX, stickOriginY;
static char modeError[96];
static u64 quitHeldSince;

static void loadSettings(void)
{
    FILE *f = fopen(CONFIG_PATH, "r");
    if (!f) return;
    char line[128];
    while (fgets(line, sizeof(line), f)) {
        line[strcspn(line, "\r\n")] = '\0';
        if (!strncmp(line, "host=", 5)) snprintf(settings.host, sizeof(settings.host), "%.63s", line + 5);
        else if (!strncmp(line, "port=", 5)) settings.port = atoi(line + 5);
        else if (!strncmp(line, "token=", 6)) snprintf(settings.token, sizeof(settings.token), "%.39s", line + 6);
    }
    fclose(f);
    if (settings.port <= 0 || settings.port > 65535) settings.port = TC_PORT;
    if (!settings.token[0]) strcpy(settings.token, "-");
}

static void saveSettings(void)
{
    mkdir("sdmc:/3ds", 0777);
    FILE *f = fopen(CONFIG_PATH, "w");
    if (!f) return;
    fprintf(f, "host=%s\nport=%d\ntoken=%s\n", settings.host, settings.port, settings.token);
    fclose(f);
}

static void resetDeck(void)
{
    for (int i = 0; i < DECK_BUTTONS; i++) {
        snprintf(deck[i].label, sizeof(deck[i].label), "%d", i + 1);
        deck[i].rgb = 0x303846;
    }
}

static void resetInput(void)
{
    sentMask = 0;
    memset(sentStick, 0, sizeof(sentStick));
    activeHit.kind = HIT_NONE;
    activeHit.id = -1;
    touching = false;
    modeError[0] = '\0';
    quitHeldSince = 0;
}

static void enterState(State next)
{
    state = next;
    stateSince = osGetTime();
}

static void startSearching(void)
{
    connClose(&conn);
    discoveryClose(&discoveryFd);
    discoveryFd = discoveryOpen();
    lastDiscovery = 0;
    enterState(STATE_SEARCHING);
}

static void fail(const char *message)
{
    connClose(&conn);
    discoveryClose(&discoveryFd);
    snprintf(errorMessage, sizeof(errorMessage), "%s", message);
    enterState(STATE_ERROR);
}

static void startConnecting(const char *host, int port)
{
    discoveryClose(&discoveryFd);
    snprintf(targetHost, sizeof(targetHost), "%s", host);
    targetPort = port;
    if (!connOpen(&conn, host, port)) {
        fail("Could not open a connection");
        return;
    }
    enterState(STATE_CONNECTING);
}

static void promptManualAddress(void)
{
    SwkbdState keyboard;
    char text[TC_HOST_MAX] = "";
    swkbdInit(&keyboard, SWKBD_TYPE_NUMPAD, 2, 15);
    swkbdSetNumpadKeys(&keyboard, L'.', 0);
    swkbdSetHintText(&keyboard, "Computer's IP address");
    if (settings.host[0]) swkbdSetInitialText(&keyboard, settings.host);
    swkbdSetValidation(&keyboard, SWKBD_NOTEMPTY_NOTBLANK, 0, 0);
    if (swkbdInputText(&keyboard, text, sizeof(text)) == SWKBD_BUTTON_CONFIRM)
        startConnecting(text, TC_PORT);
}

static void promptPin(void)
{
    SwkbdState keyboard;
    char pin[8] = "";
    swkbdInit(&keyboard, SWKBD_TYPE_NUMPAD, 2, 6);
    swkbdSetHintText(&keyboard, "PIN shown by the companion app");
    swkbdSetValidation(&keyboard, SWKBD_FIXEDLEN, 0, 0);
    if (swkbdInputText(&keyboard, pin, sizeof(pin)) != SWKBD_BUTTON_CONFIRM) {
        fail("Pairing cancelled");
        return;
    }
    connSend(&conn, "PIN %s", pin);
    lastReceived = osGetTime();
}

static void handleLine(const char *line)
{
    lastReceived = osGetTime();

    if (!strcmp(line, "NEEDPIN")) {
        promptPin();
    } else if (!strncmp(line, "TOKEN ", 6)) {
        snprintf(settings.token, sizeof(settings.token), "%.39s", line + 6);
    } else if (!strncmp(line, "OK ", 3)) {
        snprintf(pcName, sizeof(pcName), "%.63s", line + 3);
        snprintf(settings.host, sizeof(settings.host), "%s", targetHost);
        settings.port = targetPort;
        saveSettings();
        resetInput();
        view = VIEW_PAD;
        lastPing = 0;
        enterState(STATE_CONNECTED);
    } else if (!strncmp(line, "DENY ", 5)) {
        char message[128];
        snprintf(message, sizeof(message), "Refused: %.100s", line + 5);
        fail(message);
    } else if (!strncmp(line, "MODE game ", 10)) {
        snprintf(modeError, sizeof(modeError), "%.95s", strcmp(line + 10, "ok") ? line + 10 : "");
    } else if (!strncmp(line, "BTN ", 4)) {
        int id = -1, consumed = 0;
        unsigned int rgb = 0;
        if (sscanf(line + 4, "%d %6x %n", &id, &rgb, &consumed) >= 2 && id >= 0 && id < DECK_BUTTONS) {
            deck[id].rgb = rgb;
            snprintf(deck[id].label, sizeof(deck[id].label), "%.63s", consumed ? line + 4 + consumed : "");
        }
    }
}

static u32 buttonMask(u32 held)
{
    /* Order must match docs/protocol.md. */
    static const u32 keys[] = {
        KEY_A, KEY_B, KEY_X, KEY_Y, KEY_L, KEY_R, KEY_ZL, KEY_ZR,
        KEY_DUP, KEY_DDOWN, KEY_DLEFT, KEY_DRIGHT, KEY_START, KEY_SELECT
    };
    u32 mask = 0;
    for (unsigned i = 0; i < sizeof(keys) / sizeof(keys[0]); i++)
        if (held & keys[i]) mask |= 1u << i;
    return mask;
}

static int deadzone(int value)
{
    return abs(value) < STICK_DEADZONE ? 0 : value;
}

static void releaseTouch(void)
{
    if (!touching) return;
    if (activeHit.kind == HIT_PAD || activeHit.kind == HIT_SCROLL || activeHit.kind == HIT_STICK) connSend(&conn, "U");
    else if (activeHit.kind == HIT_BUTTON) connSend(&conn, "V %d 0", activeHit.id);
    touching = false;
    activeHit.kind = HIT_NONE;
    activeHit.id = -1;
}

static int clamp100(int value)
{
    return value > 100 ? 100 : value < -100 ? -100 : value;
}

static void switchView(View next)
{
    bool wasGame = view == VIEW_GAME;
    view = next;
    if (wasGame == (next == VIEW_GAME)) return;
    modeError[0] = '\0';
    quitHeldSince = 0;
    connSend(&conn, "M %s", next == VIEW_GAME ? "game" : "pad");
    /* The computer forgets what was held when the mode changes, so report it again. */
    sentMask = 0;
    memset(sentStick, 0, sizeof(sentStick));
}

static void sendInput(u32 held, bool newKeys)
{
    u32 mask = buttonMask(held);
    if (mask != sentMask) {
        connSend(&conn, "K %lx", (unsigned long)mask);
        sentMask = mask;
    }

    circlePosition circle = { 0, 0 }, cstick = { 0, 0 };
    hidCircleRead(&circle);
    bool isNew3ds = false;
    APT_CheckNew3DS(&isNew3ds);
    if (isNew3ds) hidCstickRead(&cstick);
    int stick[4] = { deadzone(circle.dx), deadzone(circle.dy), deadzone(cstick.dx), deadzone(cstick.dy) };
    if (view == VIEW_GAME) {
        /* Games want a round dead zone, or diagonals snap to the axes. */
        bool circleIdle = circle.dx * circle.dx + circle.dy * circle.dy < GAME_DEADZONE * GAME_DEADZONE;
        bool cstickIdle = cstick.dx * cstick.dx + cstick.dy * cstick.dy < GAME_DEADZONE * GAME_DEADZONE;
        stick[0] = circleIdle ? 0 : circle.dx;
        stick[1] = circleIdle ? 0 : circle.dy;
        stick[2] = cstickIdle ? 0 : cstick.dx;
        stick[3] = cstickIdle ? 0 : cstick.dy;
    }
    if (memcmp(stick, sentStick, sizeof(stick)) != 0) {
        connSend(&conn, "A %d %d %d %d", stick[0], stick[1], stick[2], stick[3]);
        memcpy(sentStick, stick, sizeof(stick));
    }

    if (!(held & KEY_TOUCH)) {
        releaseTouch();
        return;
    }

    touchPosition touch;
    hidTouchRead(&touch);

    /* A touch belongs to wherever it started until the stylus lifts. */
    if (!touching) {
        if (!newKeys) return;
        touching = true;
        activeHit = uiHitTest(view, touch.px, touch.py);
        if (activeHit.kind == HIT_BUTTON) {
            connSend(&conn, "V %d 1", activeHit.id);
        } else if (activeHit.kind == HIT_SWITCH_VIEW) {
            switchView((View)activeHit.id);
        }
        sentX = sentY = -1;
        stickOriginX = touch.px;
        stickOriginY = touch.py;
    }

    /* The stick centres wherever the stylus lands. */
    if (activeHit.kind == HIT_STICK && (touch.px != sentX || touch.py != sentY)) {
        connSend(&conn, "R %d %d", clamp100((touch.px - stickOriginX) * 100 / TOUCH_STICK_RADIUS),
                 clamp100((stickOriginY - touch.py) * 100 / TOUCH_STICK_RADIUS));
        sentX = touch.px;
        sentY = touch.py;
    }

    if ((activeHit.kind == HIT_PAD || activeHit.kind == HIT_SCROLL) && (touch.px != sentX || touch.py != sentY)) {
        connSend(&conn, "T %c %d %d", activeHit.kind == HIT_PAD ? 'P' : 'S', touch.px, touch.py);
        sentX = touch.px;
        sentY = touch.py;
    }
}

static void update(u32 down, u32 held)
{
    u64 now = osGetTime();

    switch (state) {
    case STATE_SEARCHING: {
        if (down & KEY_X) {
            promptManualAddress();
            break;
        }
        if (discoveryFd < 0) {
            discoveryFd = discoveryOpen();
            break;
        }
        if (now - lastDiscovery >= DISCOVERY_INTERVAL_MS) {
            discoverySend(discoveryFd);
            lastDiscovery = now;
        }
        char host[TC_HOST_MAX];
        int port;
        if (discoveryReceive(discoveryFd, host, sizeof(host), &port)) {
            startConnecting(host, port);
        } else if (settings.host[0] && now - stateSince >= SAVED_HOST_AFTER_MS) {
            /* Some routers drop broadcasts, so fall back to the last computer. */
            startConnecting(settings.host, settings.port);
        }
        break;
    }

    case STATE_CONNECTING: {
        int result = connPoll(&conn);
        if (result > 0) {
            u8 model = 0;
            bool haveModel = R_SUCCEEDED(CFGU_GetSystemModel(&model));
            static const char *names[] = { "3DS", "3DS XL", "New 3DS", "2DS", "New 3DS XL", "New 2DS XL" };
            connSend(&conn, "HELLO 1 %s %s", settings.token,
                     haveModel && model < 6 ? names[model] : "Nintendo 3DS");
            lastReceived = now;
            enterState(STATE_HANDSHAKE);
        } else if (result < 0) {
            fail("No answer from the computer");
        }
        break;
    }

    case STATE_HANDSHAKE:
    case STATE_CONNECTED: {
        if (!connPump(&conn)) {
            fail("Connection lost");
            break;
        }
        char line[TC_LINE_MAX];
        while (conn.fd >= 0 && connReadLine(&conn, line, sizeof(line)))
            handleLine(line);
        if (conn.fd < 0) break;

        now = osGetTime();
        if (now > lastReceived && now - lastReceived > LINK_TIMEOUT_MS) {
            fail("Computer stopped responding");
            break;
        }
        if (state == STATE_CONNECTED) {
            sendInput(held, (down & KEY_TOUCH) != 0);
            if (now - lastPing >= PING_INTERVAL_MS) {
                connSend(&conn, "PING");
                lastPing = now;
            }
            if (!connPump(&conn)) fail("Connection lost");
        }
        break;
    }

    case STATE_ERROR:
        if (down & KEY_A) startSearching();
        else if (down & KEY_X) promptManualAddress();
        break;
    }
}

static void draw(void)
{
    char detail[160] = "";
    const char *title = "";
    const char *help = "START: quit";

    switch (state) {
    case STATE_SEARCHING:
        title = "Searching...";
        snprintf(detail, sizeof(detail), "Open the companion app on your computer");
        help = "X: enter IP address    START: quit";
        break;
    case STATE_CONNECTING:
    case STATE_HANDSHAKE:
        title = "Connecting...";
        snprintf(detail, sizeof(detail), "%s", targetHost);
        break;
    case STATE_CONNECTED:
        title = "Connected";
        snprintf(detail, sizeof(detail), "%s", pcName);
        help = "Hold START + SELECT to quit";
        if (view == VIEW_GAME) {
            title = modeError[0] ? "Controller unavailable" : "Controller mode";
            if (modeError[0]) snprintf(detail, sizeof(detail), "%s", modeError);
            help = "Hold START + SELECT for 2 seconds to quit";
        }
        break;
    case STATE_ERROR:
        title = "Disconnected";
        snprintf(detail, sizeof(detail), "%s", errorMessage);
        help = "A: retry    X: enter IP address    START: quit";
        break;
    }

    int pressed = touching && activeHit.kind == HIT_BUTTON ? activeHit.id : -1;
    uiDraw(title, detail, help, state == STATE_CONNECTED, view, deck, pressed);
}

int main(void)
{
    if (!uiInit()) {
        uiExit();
        return 1;
    }
    cfguInit();
    bool haveIrrst = R_SUCCEEDED(irrstInit()); /* C-Stick, New 3DS only. */
    bool haveNet = netInit();

    connReset(&conn);
    resetDeck();
    loadSettings();
    if (haveNet) startSearching();
    else fail("Could not start networking");

    while (aptMainLoop()) {
        hidScanInput();
        u32 down = hidKeysDown();
        u32 held = hidKeysHeld();

        if (state == STATE_CONNECTED) {
            if ((held & KEY_START) && (held & KEY_SELECT)) {
                /* Games use these two together, so controller mode wants a long hold. */
                if (!quitHeldSince) quitHeldSince = osGetTime();
                if (view != VIEW_GAME || osGetTime() - quitHeldSince >= GAME_QUIT_HOLD_MS) break;
            } else {
                quitHeldSince = 0;
            }
        } else if (down & KEY_START) {
            break;
        }

        if (haveNet) update(down, held);
        draw();
    }

    connClose(&conn);
    discoveryClose(&discoveryFd);
    netExit();
    if (haveIrrst) irrstExit();
    cfguExit();
    uiExit();
    return 0;
}
