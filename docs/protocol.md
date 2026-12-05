# TouchCentre protocol, version 1

The 3DS is deliberately "dumb": it reports raw touch, button and stick state and
draws whatever buttons the PC tells it to. Gestures, key mappings and macros all
live in the companion app.

## Discovery (UDP 41830)

The 3DS broadcasts `3DSTC?1`. Each companion replies to the sender with
`3DSTC!1 <tcp-port> <computer name>`.

## Session (TCP, default port 41830)

UTF-8 text, one message per line, terminated by `\n`. Lines longer than 256 bytes
close the connection.

### 3DS to computer

| Message | Meaning |
| --- | --- |
| `HELLO 1 <token or -> <name>` | First message. |
| `PIN <6 digits>` | Answer to `NEEDPIN`. |
| `T P <x> <y>` | Touch on the trackpad area, in bottom-screen pixels. |
| `T S <x> <y>` | Touch on the scroll strip. |
| `U` | Touch lifted. |
| `K <hex mask>` | Physical buttons currently held (bit order below). |
| `V <id> <1 or 0>` | On-screen button pressed or released. 0-11 are configurable, 100 is left click, 101 is right click. |
| `A <cx> <cy> <sx> <sy>` | Circle Pad and C-Stick position. |
| `M game` or `M pad` | Enter or leave controller mode. Everything held is released first. |
| `R <x> <y>` | Touchscreen right stick in controller mode, -100 to 100, up positive. `U` centres it. |
| `PING` | Sent every second. |

Button mask bits, from bit 0: A, B, X, Y, L, R, ZL, ZR, Up, Down, Left, Right, Start, Select.

### Computer to 3DS

| Message | Meaning |
| --- | --- |
| `NEEDPIN` | Token missing or unknown, or the last PIN was wrong. |
| `TOKEN <32 hex>` | Pairing succeeded; store this token. |
| `OK <computer name>` | Session is live. |
| `DENY <reason>` | Refused; the connection closes. |
| `CFG` / `BTN <id> <rrggbb> <label>` / `END` | Button layout. Sent after `OK` and on every change. |
| `PONG` | Reply to `PING`. |
| `MODE <game or pad> <ok or reason>` | Answer to `M`. |

In controller mode `K`, `A` and `V 200`-`206` (LT, RT, LB, RB, L3, R3, Guide) drive a
virtual Xbox 360 controller instead of the keyboard and mouse.

## Safety rules

- Either side drops the connection after 5 seconds of silence.
- The companion releases every held key and mouse button when a session ends.
- Only one 3DS is active at a time; a newly authenticated one replaces the old one.
- Five wrong PINs generate a new PIN and block pairing for 30 seconds.
- Connections from public internet addresses are refused.
- Traffic is **not encrypted**. Use it on a network you trust.
