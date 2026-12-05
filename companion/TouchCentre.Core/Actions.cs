namespace TouchCentre.Core;

public enum ActionType
{
    None,
    Shortcut,
    Mouse,
    Macro,
    Text,
    Open,
}

public enum MouseButton
{
    Left,
    Right,
    Middle,
    Back,
    Forward,
}

public sealed class ActionBinding
{
    public ActionType Type { get; set; } = ActionType.None;

    /// <summary>Chord, mouse button name, macro script, literal text or file/URL, depending on Type.</summary>
    public string Value { get; set; } = "";

    public ActionBinding Clone() => new() { Type = Type, Value = Value };

    /// <summary>Returns a message describing what is wrong, or null when the binding is usable.</summary>
    public string? Validate()
    {
        switch (Type)
        {
            case ActionType.Shortcut:
                return KeyNames.TryParseChord(Value, out _, out var error) ? null : error;
            case ActionType.Mouse:
                return Enum.TryParse<MouseButton>(Value, true, out var button) && Enum.IsDefined(button)
                    ? null
                    : "Use left, right, middle, back or forward";
            case ActionType.Macro:
                return Core.Macro.TryParse(Value, out _, out var macroError) ? null : macroError;
            case ActionType.Open:
                return string.IsNullOrWhiteSpace(Value) ? "Enter a file, app or URL" : null;
            default:
                return null;
        }
    }
}

public abstract record MacroStep;

public sealed record ChordStep(Key[] Keys) : MacroStep;

public sealed record KeyStep(Key Key, bool Down) : MacroStep;

public sealed record TextStep(string Text) : MacroStep;

public sealed record WaitStep(int Milliseconds) : MacroStep;

public sealed record ClickStep(MouseButton Button) : MacroStep;

public sealed record OpenStep(string Target) : MacroStep;

/// <summary>
/// One step per line: a chord (ctrl+c), "text ...", "wait 200", "click left",
/// "down shift", "up shift" or "open https://...". Lines starting with # are comments.
/// </summary>
public static class Macro
{
    public const int MaxWaitMs = 10_000;

    public static bool TryParse(string script, out List<MacroStep> steps, out string error)
    {
        steps = [];
        error = "";
        var lines = script.Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            var line = lines[i].TrimEnd('\r').TrimStart();
            if (line.Length == 0 || line.StartsWith('#')) continue;

            var space = line.IndexOf(' ');
            var command = (space < 0 ? line : line[..space]).ToLowerInvariant();
            var rest = space < 0 ? "" : line[(space + 1)..];
            string? problem = null;

            switch (command)
            {
                case "text":
                    steps.Add(new TextStep(rest));
                    break;
                case "wait":
                    if (int.TryParse(rest.Trim(), out var ms) && ms is >= 0 and <= MaxWaitMs) steps.Add(new WaitStep(ms));
                    else problem = $"wait needs a number from 0 to {MaxWaitMs}";
                    break;
                case "click":
                    if (Enum.TryParse<MouseButton>(rest.Trim(), true, out var button) && Enum.IsDefined(button)) steps.Add(new ClickStep(button));
                    else problem = "click needs left, right, middle, back or forward";
                    break;
                case "down":
                case "up":
                    // "down" and "up" alone are the arrow keys.
                    if (rest.Trim().Length == 0) goto default;
                    if (KeyNames.TryParse(rest.Trim(), out var key)) steps.Add(new KeyStep(key, command == "down"));
                    else problem = $"Unknown key \"{rest.Trim()}\"";
                    break;
                case "open":
                    if (rest.Trim().Length > 0) steps.Add(new OpenStep(rest.Trim()));
                    else problem = "open needs a file, app or URL";
                    break;
                default:
                    if (KeyNames.TryParseChord(line.Trim(), out var keys, out var chordError)) steps.Add(new ChordStep(keys));
                    else problem = chordError;
                    break;
            }

            if (problem is not null)
            {
                error = $"Line {i + 1}: {problem}";
                steps = [];
                return false;
            }
        }

        return true;
    }
}
