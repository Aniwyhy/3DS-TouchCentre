using System.Diagnostics;
using System.Runtime.InteropServices;
using TouchCentre.Core;

namespace TouchCentre.App.Platform;

/// <summary>
/// Quartz event synthesis. macOS only delivers these once the app is allowed under
/// System Settings > Privacy and Security > Accessibility.
/// </summary>
internal sealed class MacInjector : IInputInjector
{
    private const string CoreGraphics = "/System/Library/Frameworks/CoreGraphics.framework/CoreGraphics";
    private const string CoreFoundation = "/System/Library/Frameworks/CoreFoundation.framework/CoreFoundation";
    private const string ApplicationServices = "/System/Library/Frameworks/ApplicationServices.framework/ApplicationServices";
    private const string ObjC = "/usr/lib/libobjc.A.dylib";

    private const ulong FlagShift = 0x20000, FlagControl = 0x40000, FlagOption = 0x80000, FlagCommand = 0x100000;
    private const ulong FlagNumericPad = 0x200000, FlagFunction = 0x800000;

    private const uint MouseMoved = 5;
    private const int FieldClickState = 1, FieldButtonNumber = 3, FieldDeltaX = 4, FieldDeltaY = 5;
    private const double PixelsPerNotch = 40;
    private const long DoubleClickMs = 400;

    [StructLayout(LayoutKind.Sequential)]
    private struct Point
    {
        public double X, Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public Point Origin;
        public double Width, Height;
    }

    [DllImport(CoreGraphics)] private static extern nint CGEventCreate(nint source);
    [DllImport(CoreGraphics)] private static extern Point CGEventGetLocation(nint e);
    [DllImport(CoreGraphics)] private static extern nint CGEventCreateMouseEvent(nint source, uint type, Point position, uint button);
    [DllImport(CoreGraphics)] private static extern nint CGEventCreateKeyboardEvent(nint source, ushort keyCode, [MarshalAs(UnmanagedType.I1)] bool keyDown);
    [DllImport(CoreGraphics)] private static extern nint CGEventCreateScrollWheelEvent2(nint source, uint units, uint wheelCount, int wheel1, int wheel2, int wheel3);
    [DllImport(CoreGraphics)] private static extern void CGEventKeyboardSetUnicodeString(nint e, nuint length, [MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.U2)] char[] text);
    [DllImport(CoreGraphics)] private static extern void CGEventSetIntegerValueField(nint e, int field, long value);
    [DllImport(CoreGraphics)] private static extern void CGEventSetFlags(nint e, ulong flags);
    [DllImport(CoreGraphics)] private static extern void CGEventPost(uint tap, nint e);
    [DllImport(CoreGraphics)] private static extern int CGGetDisplaysWithPoint(Point point, uint max, [Out] uint[] displays, out uint count);
    [DllImport(CoreGraphics)] private static extern Rect CGDisplayBounds(uint display);
    [DllImport(CoreFoundation)] private static extern void CFRelease(nint obj);
    [DllImport(ApplicationServices)] [return: MarshalAs(UnmanagedType.I1)] private static extern bool AXIsProcessTrusted();

    [DllImport(ObjC)] private static extern nint objc_getClass(string name);
    [DllImport(ObjC)] private static extern nint sel_registerName(string name);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")]
    private static extern nint SendSystemEvent(nint receiver, nint selector, nuint type, Point location, nuint flags,
        double timestamp, nint windowNumber, nint context, short subtype, nint data1, nint data2);

    [DllImport(ObjC, EntryPoint = "objc_msgSend")] private static extern nint SendMessage(nint receiver, nint selector);
    [DllImport(ObjC)] private static extern nint objc_autoreleasePoolPush();
    [DllImport(ObjC)] private static extern void objc_autoreleasePoolPop(nint pool);

    private readonly HashSet<MouseButton> _down = [];
    private ulong _flags;
    private long _lastClickAt;
    private MouseButton _lastClickButton;
    private Point _lastClickPosition;
    private int _clickCount = 1;
    private double _scrollX, _scrollY;

    public static bool HasAccessibilityPermission() => AXIsProcessTrusted();

    private static Point CurrentPosition()
    {
        var e = CGEventCreate(0);
        var point = CGEventGetLocation(e);
        CFRelease(e);
        return point;
    }

    private void Post(nint e, ulong extraFlags = 0)
    {
        if (e == 0) return;
        CGEventSetFlags(e, _flags | extraFlags);
        CGEventPost(0, e);
        CFRelease(e);
    }

    public void MoveMouse(int dx, int dy)
    {
        var from = CurrentPosition();
        var to = Clamp(from, new Point { X = from.X + dx, Y = from.Y + dy });

        // While a button is held macOS expects "dragged" events, not "moved".
        uint type = MouseMoved, button = 0;
        if (_down.Contains(MouseButton.Left)) type = 6;
        else if (_down.Contains(MouseButton.Right)) (type, button) = (7, 1);
        else if (_down.Count > 0) (type, button) = (27, ButtonNumber(_down.First()));

        var e = CGEventCreateMouseEvent(0, type, to, button);
        if (e == 0) return;
        CGEventSetIntegerValueField(e, FieldDeltaX, dx);
        CGEventSetIntegerValueField(e, FieldDeltaY, dy);
        Post(e);
    }

    private static Point Clamp(Point from, Point to)
    {
        var displays = new uint[1];
        if (CGGetDisplaysWithPoint(to, 1, displays, out var count) == 0 && count > 0) return to;
        if (CGGetDisplaysWithPoint(from, 1, displays, out count) != 0 || count == 0) return to;
        var r = CGDisplayBounds(displays[0]);
        return new Point
        {
            X = Math.Clamp(to.X, r.Origin.X, r.Origin.X + r.Width - 1),
            Y = Math.Clamp(to.Y, r.Origin.Y, r.Origin.Y + r.Height - 1),
        };
    }

    public void Scroll(int dx, int dy)
    {
        _scrollX += dx * PixelsPerNotch / 120;
        _scrollY += dy * PixelsPerNotch / 120;
        int x = (int)_scrollX, y = (int)_scrollY;
        if (x == 0 && y == 0) return;
        _scrollX -= x;
        _scrollY -= y;
        // Quartz treats positive horizontal values as "left".
        Post(CGEventCreateScrollWheelEvent2(0, 0, 2, y, -x, 0));
    }

    private static uint ButtonNumber(MouseButton button) => button switch
    {
        MouseButton.Left => 0,
        MouseButton.Right => 1,
        MouseButton.Middle => 2,
        MouseButton.Back => 3,
        _ => 4,
    };

    public void Button(MouseButton button, bool down)
    {
        var position = CurrentPosition();
        var type = button switch
        {
            MouseButton.Left => down ? 1u : 2u,
            MouseButton.Right => down ? 3u : 4u,
            _ => down ? 25u : 26u,
        };

        if (down)
        {
            // macOS does not infer double clicks from synthetic events.
            var now = Environment.TickCount64;
            var near = Math.Abs(position.X - _lastClickPosition.X) < 5 && Math.Abs(position.Y - _lastClickPosition.Y) < 5;
            _clickCount = button == _lastClickButton && near && now - _lastClickAt < DoubleClickMs ? _clickCount + 1 : 1;
            _lastClickAt = now;
            _lastClickButton = button;
            _lastClickPosition = position;
            _down.Add(button);
        }
        else
        {
            _down.Remove(button);
        }

        var e = CGEventCreateMouseEvent(0, type, position, ButtonNumber(button));
        if (e == 0) return;
        CGEventSetIntegerValueField(e, FieldClickState, _clickCount);
        CGEventSetIntegerValueField(e, FieldButtonNumber, ButtonNumber(button));
        Post(e);
    }

    public void Key(Key key, bool down)
    {
        if (MediaKeyCode(key) is { } media)
        {
            PostMediaKey(media, down);
            return;
        }

        var flag = key switch
        {
            Core.Key.Shift => FlagShift,
            Core.Key.Ctrl => FlagControl,
            Core.Key.Alt => FlagOption,
            Core.Key.Meta => FlagCommand,
            _ => 0UL,
        };
        if (down) _flags |= flag;
        else _flags &= ~flag;

        // Real arrow keys carry these flags, and Mission Control shortcuts require them.
        var extra = key is Core.Key.Up or Core.Key.Down or Core.Key.Left or Core.Key.Right
            ? FlagNumericPad | FlagFunction
            : 0UL;
        Post(CGEventCreateKeyboardEvent(0, KeyCode(key), down), extra);
    }

    public void TypeText(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (i > 0)
            {
                Key(Core.Key.Enter, true);
                Key(Core.Key.Enter, false);
            }

            // A single event carries at most 20 UTF-16 units; never split a surrogate pair.
            for (var start = 0; start < lines[i].Length;)
            {
                var length = Math.Min(20, lines[i].Length - start);
                if (length > 1 && char.IsHighSurrogate(lines[i][start + length - 1])) length--;
                var chunk = lines[i].Substring(start, length).ToCharArray();
                foreach (var down in new[] { true, false })
                {
                    var e = CGEventCreateKeyboardEvent(0, 0, down);
                    if (e == 0) return;
                    CGEventKeyboardSetUnicodeString(e, (nuint)chunk.Length, chunk);
                    Post(e);
                }

                start += length;
            }
        }
    }

    public void Open(string target)
    {
        var info = new ProcessStartInfo("/usr/bin/open");
        // A bare name such as "Safari" is an application; anything else is a path or URL.
        if (!target.Contains('/') && !target.Contains(':') && !File.Exists(target)) info.ArgumentList.Add("-a");
        info.ArgumentList.Add(target);
        Process.Start(info)?.Dispose();
    }

    private static int? MediaKeyCode(Key key) => key switch
    {
        Core.Key.VolumeUp => 0,
        Core.Key.VolumeDown => 1,
        Core.Key.Mute => 7,
        Core.Key.PlayPause => 16,
        Core.Key.NextTrack => 17,
        Core.Key.PrevTrack => 18,
        _ => null,
    };

    /// <summary>Media keys only exist as AppKit "system defined" events.</summary>
    private static void PostMediaKey(int code, bool down)
    {
        var pool = objc_autoreleasePoolPush();
        try
        {
            var state = down ? 0xA : 0xB;
            var ns = SendSystemEvent(
                objc_getClass("NSEvent"),
                sel_registerName("otherEventWithType:location:modifierFlags:timestamp:windowNumber:context:subtype:data1:data2:"),
                14, default, (nuint)(state << 8), 0, 0, 0, 8, (code << 16) | (state << 8), -1);
            if (ns == 0) return;
            var e = SendMessage(ns, sel_registerName("CGEvent"));
            if (e != 0) CGEventPost(0, e);
        }
        finally
        {
            objc_autoreleasePoolPop(pool);
        }
    }

    // Virtual key codes of the ANSI layout.
    private static ushort KeyCode(Key key) => key switch
    {
        Core.Key.A => 0, Core.Key.S => 1, Core.Key.D => 2, Core.Key.F => 3, Core.Key.H => 4, Core.Key.G => 5,
        Core.Key.Z => 6, Core.Key.X => 7, Core.Key.C => 8, Core.Key.V => 9, Core.Key.B => 11, Core.Key.Q => 12,
        Core.Key.W => 13, Core.Key.E => 14, Core.Key.R => 15, Core.Key.Y => 16, Core.Key.T => 17,
        Core.Key.D1 => 18, Core.Key.D2 => 19, Core.Key.D3 => 20, Core.Key.D4 => 21, Core.Key.D6 => 22,
        Core.Key.D5 => 23, Core.Key.Equals => 24, Core.Key.D9 => 25, Core.Key.D7 => 26, Core.Key.Minus => 27,
        Core.Key.D8 => 28, Core.Key.D0 => 29, Core.Key.RightBracket => 30, Core.Key.O => 31, Core.Key.U => 32,
        Core.Key.LeftBracket => 33, Core.Key.I => 34, Core.Key.P => 35, Core.Key.Enter => 36, Core.Key.L => 37,
        Core.Key.J => 38, Core.Key.Quote => 39, Core.Key.K => 40, Core.Key.Semicolon => 41,
        Core.Key.Backslash => 42, Core.Key.Comma => 43, Core.Key.Slash => 44, Core.Key.N => 45, Core.Key.M => 46,
        Core.Key.Period => 47, Core.Key.Tab => 48, Core.Key.Space => 49, Core.Key.Backtick => 50,
        Core.Key.Backspace => 51, Core.Key.Escape => 53, Core.Key.Meta => 55, Core.Key.Shift => 56,
        Core.Key.CapsLock => 57, Core.Key.Alt => 58, Core.Key.Ctrl => 59,
        Core.Key.F17 => 64, Core.Key.F18 => 79, Core.Key.F19 => 80, Core.Key.F20 => 90,
        Core.Key.F5 => 96, Core.Key.F6 => 97, Core.Key.F7 => 98, Core.Key.F3 => 99, Core.Key.F8 => 100,
        Core.Key.F9 => 101, Core.Key.F11 => 103, Core.Key.F13 => 105, Core.Key.F16 => 106, Core.Key.F14 => 107,
        Core.Key.F10 => 109, Core.Key.F12 => 111, Core.Key.F15 => 113, Core.Key.Insert => 114,
        Core.Key.Home => 115, Core.Key.PageUp => 116, Core.Key.Delete => 117, Core.Key.F4 => 118,
        Core.Key.End => 119, Core.Key.F2 => 120, Core.Key.PageDown => 121, Core.Key.F1 => 122,
        Core.Key.Left => 123, Core.Key.Right => 124, Core.Key.Down => 125, Core.Key.Up => 126,
        // Mac keyboards have no Print Screen key; F13 sits in its place.
        Core.Key.PrintScreen => 105,
        _ => throw new ArgumentOutOfRangeException(nameof(key), key, "Unsupported key"),
    };
}
