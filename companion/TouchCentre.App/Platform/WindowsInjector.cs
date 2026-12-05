using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using TouchCentre.Core;

namespace TouchCentre.App.Platform;

internal sealed class WindowsInjector : IInputInjector
{
    private const uint InputMouse = 0;
    private const uint InputKeyboard = 1;

    private const uint MouseMoveFlag = 0x0001;
    private const uint LeftDown = 0x0002, LeftUp = 0x0004;
    private const uint RightDown = 0x0008, RightUp = 0x0010;
    private const uint MiddleDown = 0x0020, MiddleUp = 0x0040;
    private const uint XDown = 0x0080, XUp = 0x0100;
    private const uint Wheel = 0x0800, HWheel = 0x1000;

    private const uint ExtendedKey = 0x0001;
    private const uint KeyUpFlag = 0x0002;
    private const uint Unicode = 0x0004;

    [StructLayout(LayoutKind.Sequential)]
    private struct MouseInput
    {
        public int Dx, Dy;
        public uint MouseData, Flags, Time;
        public nint ExtraInfo;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct KeyboardInput
    {
        public ushort Vk, Scan;
        public uint Flags, Time;
        public nint ExtraInfo;
    }

    [StructLayout(LayoutKind.Explicit)]
    private struct InputUnion
    {
        [FieldOffset(0)] public MouseInput Mouse;
        [FieldOffset(0)] public KeyboardInput Keyboard;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Input
    {
        public uint Type;
        public InputUnion Data;
    }

    [DllImport("user32.dll", SetLastError = true)]
    private static extern uint SendInput(uint count, Input[] inputs, int size);

    [DllImport("user32.dll")]
    private static extern uint MapVirtualKeyW(uint code, uint mapType);

    private static void Send(params Input[] inputs)
    {
        // Fails silently for elevated windows (UIPI); there is nothing useful to report then.
        SendInput((uint)inputs.Length, inputs, Marshal.SizeOf<Input>());
    }

    private static Input Mouse(uint flags, int dx = 0, int dy = 0, int data = 0) => new()
    {
        Type = InputMouse,
        Data = new InputUnion { Mouse = new MouseInput { Dx = dx, Dy = dy, Flags = flags, MouseData = unchecked((uint)data) } },
    };

    private static Input Keyboard(ushort vk, ushort scan, uint flags) => new()
    {
        Type = InputKeyboard,
        Data = new InputUnion { Keyboard = new KeyboardInput { Vk = vk, Scan = scan, Flags = flags } },
    };

    public void MoveMouse(int dx, int dy) => Send(Mouse(MouseMoveFlag, dx, dy));

    public void Scroll(int dx, int dy)
    {
        if (dy != 0) Send(Mouse(Wheel, data: dy));
        if (dx != 0) Send(Mouse(HWheel, data: dx));
    }

    public void Button(MouseButton button, bool down)
    {
        var (flags, data) = button switch
        {
            MouseButton.Left => (down ? LeftDown : LeftUp, 0),
            MouseButton.Right => (down ? RightDown : RightUp, 0),
            MouseButton.Middle => (down ? MiddleDown : MiddleUp, 0),
            MouseButton.Back => (down ? XDown : XUp, 1),
            _ => (down ? XDown : XUp, 2),
        };
        Send(Mouse(flags, data: data));
    }

    public void Key(Key key, bool down)
    {
        var vk = VirtualKey(key);
        var flags = down ? 0u : KeyUpFlag;
        if (IsExtended(key)) flags |= ExtendedKey;
        Send(Keyboard(vk, (ushort)MapVirtualKeyW(vk, 0), flags));
    }

    public void TypeText(string text)
    {
        foreach (var c in text.Replace("\r\n", "\n"))
        {
            if (c is '\n' or '\t')
            {
                var key = c == '\n' ? Core.Key.Enter : Core.Key.Tab;
                Key(key, true);
                Key(key, false);
                continue;
            }

            Send(Keyboard(0, c, Unicode), Keyboard(0, c, Unicode | KeyUpFlag));
        }
    }

    public void Open(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
        }
        catch (Win32Exception e)
        {
            throw new InvalidOperationException($"Could not open \"{target}\": {e.Message}");
        }
    }

    private static bool IsExtended(Key key) => key is
        Core.Key.Insert or Core.Key.Delete or Core.Key.Home or Core.Key.End or Core.Key.PageUp or Core.Key.PageDown or
        Core.Key.Up or Core.Key.Down or Core.Key.Left or Core.Key.Right or Core.Key.Meta or Core.Key.PrintScreen;

    private static ushort VirtualKey(Key key)
    {
        if (key is >= Core.Key.A and <= Core.Key.Z) return (ushort)('A' + (key - Core.Key.A));
        if (key is >= Core.Key.D0 and <= Core.Key.D9) return (ushort)('0' + (key - Core.Key.D0));
        if (key is >= Core.Key.F1 and <= Core.Key.F20) return (ushort)(0x70 + (key - Core.Key.F1));
        return key switch
        {
            Core.Key.Ctrl => 0x11,
            Core.Key.Shift => 0x10,
            Core.Key.Alt => 0x12,
            Core.Key.Meta => 0x5B,
            Core.Key.Enter => 0x0D,
            Core.Key.Escape => 0x1B,
            Core.Key.Tab => 0x09,
            Core.Key.Space => 0x20,
            Core.Key.Backspace => 0x08,
            Core.Key.Delete => 0x2E,
            Core.Key.Insert => 0x2D,
            Core.Key.Home => 0x24,
            Core.Key.End => 0x23,
            Core.Key.PageUp => 0x21,
            Core.Key.PageDown => 0x22,
            Core.Key.Up => 0x26,
            Core.Key.Down => 0x28,
            Core.Key.Left => 0x25,
            Core.Key.Right => 0x27,
            Core.Key.CapsLock => 0x14,
            Core.Key.PrintScreen => 0x2C,
            Core.Key.Minus => 0xBD,
            Core.Key.Equals => 0xBB,
            Core.Key.LeftBracket => 0xDB,
            Core.Key.RightBracket => 0xDD,
            Core.Key.Backslash => 0xDC,
            Core.Key.Semicolon => 0xBA,
            Core.Key.Quote => 0xDE,
            Core.Key.Comma => 0xBC,
            Core.Key.Period => 0xBE,
            Core.Key.Slash => 0xBF,
            Core.Key.Backtick => 0xC0,
            Core.Key.VolumeUp => 0xAF,
            Core.Key.VolumeDown => 0xAE,
            Core.Key.Mute => 0xAD,
            Core.Key.PlayPause => 0xB3,
            Core.Key.NextTrack => 0xB0,
            Core.Key.PrevTrack => 0xB1,
            _ => throw new ArgumentOutOfRangeException(nameof(key), key, "Unsupported key"),
        };
    }
}
