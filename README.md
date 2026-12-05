# 3DS TouchCentre

Use a Nintendo 3DS or 2DS as a Wi-Fi trackpad, macro deck and game controller for a Windows PC or Mac.
(Controller mode is Windows only.)

![The companion app](docs/screenshot-pc.png)

<details><summary>The console screens (rendered preview)</summary>

![Console screens](docs/screens-2ds.png)

</details>

- `3ds/`: the homebrew app (C, libctru, citro2d)
- `companion/`: the desktop app (.NET 10, Avalonia)
- `docs/protocol.md`: how the two talk

## What you need

- A 3DS, 2DS, New 3DS or New 2DS that can run homebrew (Homebrew Launcher)
- Windows 10/11 or macOS 12+
- Both on the same local network

## Install

Download the files from the [latest release](https://github.com/Aniwyhy/3DS-TouchCentre/releases/latest).

**3DS:** copy `3ds-touchcentre.3dsx` to the `/3ds/` folder of the SD card, then start it
from the Homebrew Launcher.

**Windows:** unzip `TouchCentre-windows-x64.zip` and run `TouchCentre.exe`. It is not signed, so if
SmartScreen appears choose *More info*, then *Run anyway*. When Windows Firewall asks, allow it on private networks.

**macOS:** unzip `TouchCentre-osx-arm64.zip` (Apple silicon) or `-osx-x64.zip` (Intel) and move
the app to Applications. It is not notarised, so the first launch is blocked: allow it under
System Settings > Privacy & Security. Then allow it under **Accessibility** on the same page
and restart it. After updating the app you may need to remove and re-add that permission.

## First connection

1. Start the companion app. It shows a 6-digit PIN.
2. Start TouchCentre on the 3DS. It looks for your computer automatically.
3. Type the PIN on the 3DS. This is only needed once.

If the search finds nothing, press **X** on the 3DS and type the IP address shown by the
companion app (default port 41830).

## Controls

| On the touchscreen | Action |
| --- | --- |
| Drag on the pad | Move the pointer |
| Tap | Left click |
| Tap, then touch again and drag | Drag and drop |
| Strip on the right | Scroll |
| Top row | The first four deck buttons |
| **Deck** | Show all twelve deck buttons |

Default console buttons (all configurable):

| Button | Action | Button | Action |
| --- | --- | --- | --- |
| A, L | Left click | Y | Enter |
| B, R | Right click | D-pad | Arrow keys |
| X | Middle click | START | Esc |
| ZL / ZR | Back / Forward | SELECT | Play/Pause |

The Circle Pad moves the pointer and the C-Stick scrolls. Hold **START + SELECT** to quit.

## Controller mode (Windows only)

Turns the console into an Xbox 360 controller for Steam and other games. On the console tap
**Deck**, then **Controller**. It needs the [ViGEmBus](https://github.com/nefarius/ViGEmBus/releases)
driver on the PC. That project is retired, but its last release still works on Windows 10 and 11.

| Console | Controller |
| --- | --- |
| Circle Pad | Left stick |
| C-Stick (New models) or the middle of the touchscreen | Right stick |
| B, A, Y, X | A, B, X, Y (same positions as an Xbox pad) |
| L, R | LB, RB |
| ZL, ZR (New models) | LT, RT |
| START, SELECT, D-pad | Menu, View, D-pad |
| Touchscreen | LT, RT, LB, RB, L3, R3, Guide |

The companion's **Controller** tab remaps the console buttons, can match button letters
instead of positions, and can make L and R the triggers.

The touchscreen is single-touch, so you cannot use the touch right stick and a touch button
at the same time. Hold START + SELECT for 2 seconds to quit while in this mode.
Controller mode is not available on macOS, which does not let ordinary apps create game controllers.

## Configuring buttons

In the companion app, pick a touch button (label, colour, action) or a console button.
Changes save automatically and appear on the 3DS at once.

| Action type | Value |
| --- | --- |
| Keyboard shortcut | `mod+shift+s`, `alt+f4`, `playpause`. Or use **Record shortcut**. |
| Mouse button | `left`, `right`, `middle`, `back`, `forward` |
| Macro | One step per line, see below |
| Type text | Any text |
| Open app, file or URL | `https://example.com`, a file path or an app name |

`mod` means Ctrl on Windows and Command on macOS.

```text
# lines starting with # are ignored
mod+l
wait 100
text example.com
enter
down shift
click left
up shift
open https://example.com
```

Settings are stored in `%APPDATA%\3DS-TouchCentre` on Windows and
`~/Library/Application Support/3DS-TouchCentre` on macOS.

## Security

Only paired consoles can send input, and only local network addresses are accepted.
**The connection is not encrypted**: someone able to sniff your network could capture
keypresses or the pairing token. Use it on a network you trust, and use
*Unpair all consoles* if you lose a console. Avoid putting passwords in macros.

## Known limits

- The 3DS screen is single-touch, so there are no multi-finger gestures.
- Windows does not let a normal program control windows running as administrator.
- Windows' "Enhance pointer precision" applies on top of the app's acceleration.
  Set *Acceleration* to 0 if the pointer feels jumpy.

## Build it yourself

3DS app, with [devkitPro](https://devkitpro.org/wiki/Getting_Started) (`3ds-dev` group) installed:

```sh
make -C 3ds
```

Companion, with the .NET 10 SDK:

```sh
dotnet test companion/TouchCentre.slnx
dotnet run --project companion/TouchCentre.App
```

Mac app bundle (on a Mac): `bash companion/packaging/build-mac.sh osx-arm64`

## AI assistance

This project was built with substantial AI assistance: the code, icons and documentation were
written by Claude (Anthropic) at the author's direction. The author has tried it on a 2DS with
Windows. The macOS app has not been tried on a real Mac.

## Licence

[MIT](LICENSE). Not affiliated with or endorsed by Nintendo, Valve or Microsoft.
