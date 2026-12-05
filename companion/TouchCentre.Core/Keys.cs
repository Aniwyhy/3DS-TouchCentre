namespace TouchCentre.Core;

public enum Key
{
    A, B, C, D, E, F, G, H, I, J, K, L, M, N, O, P, Q, R, S, T, U, V, W, X, Y, Z,
    D0, D1, D2, D3, D4, D5, D6, D7, D8, D9,
    F1, F2, F3, F4, F5, F6, F7, F8, F9, F10, F11, F12,
    F13, F14, F15, F16, F17, F18, F19, F20,
    Ctrl, Shift, Alt, Meta,
    Enter, Escape, Tab, Space, Backspace, Delete, Insert,
    Home, End, PageUp, PageDown, Up, Down, Left, Right,
    CapsLock, PrintScreen,
    Minus, Equals, LeftBracket, RightBracket, Backslash, Semicolon, Quote, Comma, Period, Slash, Backtick,
    VolumeUp, VolumeDown, Mute, PlayPause, NextTrack, PrevTrack,
}

public static class KeyNames
{
    private static readonly Dictionary<string, Key> Names = Build();

    private static Dictionary<string, Key> Build()
    {
        var map = new Dictionary<string, Key>(StringComparer.OrdinalIgnoreCase);
        foreach (var key in Enum.GetValues<Key>()) map[key.ToString()] = key;
        for (var i = 0; i <= 9; i++)
        {
            map.Remove($"D{i}");
            map[i.ToString()] = Key.D0 + i;
        }

        map["control"] = Key.Ctrl;
        map["option"] = Key.Alt;
        map["opt"] = Key.Alt;
        map["win"] = Key.Meta;
        map["windows"] = Key.Meta;
        map["cmd"] = Key.Meta;
        map["command"] = Key.Meta;
        map["super"] = Key.Meta;
        map["return"] = Key.Enter;
        map["esc"] = Key.Escape;
        map["del"] = Key.Delete;
        map["ins"] = Key.Insert;
        map["pgup"] = Key.PageUp;
        map["pgdn"] = Key.PageDown;
        map["prtsc"] = Key.PrintScreen;
        map["-"] = Key.Minus;
        map["="] = Key.Equals;
        map["plus"] = Key.Equals;
        map["["] = Key.LeftBracket;
        map["]"] = Key.RightBracket;
        map["\\"] = Key.Backslash;
        map[";"] = Key.Semicolon;
        map["'"] = Key.Quote;
        map[","] = Key.Comma;
        map["."] = Key.Period;
        map["/"] = Key.Slash;
        map["`"] = Key.Backtick;
        return map;
    }

    /// <summary>"mod" is Ctrl on Windows and Command on macOS, so one config works on both.</summary>
    public static bool TryParse(string name, out Key key)
    {
        if (name.Equals("mod", StringComparison.OrdinalIgnoreCase))
        {
            key = OperatingSystem.IsMacOS() ? Key.Meta : Key.Ctrl;
            return true;
        }

        return Names.TryGetValue(name, out key);
    }

    public static bool IsModifier(Key key) => key is Key.Ctrl or Key.Shift or Key.Alt or Key.Meta;

    /// <summary>Parses a chord such as "ctrl+shift+s".</summary>
    public static bool TryParseChord(string text, out Key[] keys, out string error)
    {
        var parts = text.Split('+', StringSplitOptions.TrimEntries);
        var result = new List<Key>();
        foreach (var part in parts)
        {
            if (!TryParse(part, out var key))
            {
                keys = [];
                error = part.Length == 0 ? "Empty key (write the + key as \"plus\")" : $"Unknown key \"{part}\"";
                return false;
            }

            result.Add(key);
        }

        keys = result.ToArray();
        error = "";
        return true;
    }
}
