using System.Text.Json;
using System.Text.Json.Serialization;

namespace TouchCentre.Core;

/// <summary>Order matches the button mask bits in docs/protocol.md.</summary>
public enum PhysicalButton
{
    A, B, X, Y, L, R, ZL, ZR, Up, Down, Left, Right, Start, Select,
}

public enum StickMode
{
    Pointer,
    Scroll,
    Off,
}

public sealed class PointerSettings
{
    public double Sensitivity { get; set; } = 2.0;
    public double Acceleration { get; set; } = 0.6;
    public bool TapToClick { get; set; } = true;
    public bool NaturalScroll { get; set; } = true;
    public double ScrollSpeed { get; set; } = 1.0;
    public StickMode CirclePad { get; set; } = StickMode.Pointer;
    public StickMode CStick { get; set; } = StickMode.Scroll;
    public double StickSpeed { get; set; } = 1.0;

    public PointerSettings Clone() => (PointerSettings)MemberwiseClone();
}

public sealed class DeckSlot
{
    public string Label { get; set; } = "";
    public string Color { get; set; } = "#FFFFFF";
    public ActionBinding Action { get; set; } = new();

    public DeckSlot Clone() => new() { Label = Label, Color = Color, Action = Action.Clone() };
}

public sealed class AppConfig
{
    public const int DeckSize = 12;
    public const int DefaultPort = 41830;

    public int Port { get; set; } = DefaultPort;
    public PointerSettings Pointer { get; set; } = new();
    public Dictionary<PhysicalButton, ActionBinding> Buttons { get; set; } = new();
    public Dictionary<PhysicalButton, PadControl> Gamepad { get; set; } = new();
    public List<DeckSlot> Deck { get; set; } = [];

    public AppConfig Clone() => new()
    {
        Port = Port,
        Pointer = Pointer.Clone(),
        Buttons = Buttons.ToDictionary(p => p.Key, p => p.Value.Clone()),
        Deck = Deck.Select(s => s.Clone()).ToList(),
        Gamepad = new Dictionary<PhysicalButton, PadControl>(Gamepad),
    };

    /// <summary>Repairs anything missing from a hand-edited or older file.</summary>
    public AppConfig Normalize()
    {
        if (Port is <= 0 or > 65535) Port = DefaultPort;
        Pointer ??= new PointerSettings();
        Buttons ??= new Dictionary<PhysicalButton, ActionBinding>();
        Deck ??= [];
        Gamepad ??= new Dictionary<PhysicalButton, PadControl>();
        foreach (var (button, control) in GamepadMapping.Create())
            if (!Gamepad.TryGetValue(button, out var current) || !Enum.IsDefined(current)) Gamepad[button] = control;
        foreach (var button in Enum.GetValues<PhysicalButton>())
        {
            if (!Buttons.TryGetValue(button, out var binding) || binding is null) Buttons[button] = new ActionBinding();
            else binding.Value ??= "";
        }

        while (Deck.Count < DeckSize) Deck.Add(new DeckSlot());
        if (Deck.Count > DeckSize) Deck.RemoveRange(DeckSize, Deck.Count - DeckSize);
        for (var i = 0; i < Deck.Count; i++)
        {
            Deck[i] ??= new DeckSlot();
            Deck[i].Label ??= "";
            Deck[i].Color ??= "#FFFFFF";
            // Configs saved before the redesign move to the matching new colour.
            if (RetiredColors.TryGetValue(Deck[i].Color, out var replacement)) Deck[i].Color = replacement;
            Deck[i].Action ??= new ActionBinding();
            Deck[i].Action.Value ??= "";
        }

        return this;
    }

    private static readonly Dictionary<string, string> RetiredColors = new(StringComparer.OrdinalIgnoreCase)
    {
        ["#303846"] = "#FFFFFF",
        ["#2D5B8C"] = "#2FA8E0",
        ["#2F6B4F"] = "#6CC04A",
        ["#7A4A2A"] = "#F59B23",
        ["#8C2F39"] = "#E8505B",
        ["#4B3F72"] = "#8E6CC9",
        ["#1F6F78"] = "#1FBFB8",
        ["#C9A227"] = "#F7C72B",
    };

    public static AppConfig CreateDefault()
    {
        static ActionBinding Mouse(string button) => new() { Type = ActionType.Mouse, Value = button };
        static ActionBinding Keys(string chord) => new() { Type = ActionType.Shortcut, Value = chord };
        static DeckSlot Slot(string label, string chord, string color = "#FFFFFF") =>
            new() { Label = label, Color = color, Action = Keys(chord) };

        return new AppConfig
        {
            Buttons = new Dictionary<PhysicalButton, ActionBinding>
            {
                [PhysicalButton.A] = Mouse("left"),
                [PhysicalButton.B] = Mouse("right"),
                [PhysicalButton.X] = Mouse("middle"),
                [PhysicalButton.Y] = Keys("enter"),
                [PhysicalButton.L] = Mouse("left"),
                [PhysicalButton.R] = Mouse("right"),
                [PhysicalButton.ZL] = Mouse("back"),
                [PhysicalButton.ZR] = Mouse("forward"),
                [PhysicalButton.Up] = Keys("up"),
                [PhysicalButton.Down] = Keys("down"),
                [PhysicalButton.Left] = Keys("left"),
                [PhysicalButton.Right] = Keys("right"),
                [PhysicalButton.Start] = Keys("esc"),
                [PhysicalButton.Select] = Keys("playpause"),
            },
            Deck =
            [
                Slot("Copy", "mod+c", "#2FA8E0"),
                Slot("Paste", "mod+v", "#2FA8E0"),
                Slot("Undo", "mod+z", "#F59B23"),
                Slot("Switch app", OperatingSystem.IsMacOS() ? "cmd+tab" : "alt+tab", "#8E6CC9"),
                Slot("Cut", "mod+x", "#2FA8E0"),
                Slot("Redo", OperatingSystem.IsMacOS() ? "cmd+shift+z" : "ctrl+y", "#F59B23"),
                Slot("Save", "mod+s", "#6CC04A"),
                Slot("Select all", "mod+a", "#6CC04A"),
                Slot("Play/Pause", "playpause"),
                Slot("Vol -", "volumedown"),
                Slot("Vol +", "volumeup"),
                Slot("Mute", "mute"),
            ],
        }.Normalize();
    }
}

public static class JsonFile
{
    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    public static string DefaultDirectory =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "3DS-TouchCentre");

    public static T? Load<T>(string path) where T : class =>
        File.Exists(path) ? JsonSerializer.Deserialize<T>(File.ReadAllText(path), Options) : null;

    /// <summary>Writes through a temporary file so a crash cannot leave a half-written config.</summary>
    public static void Save<T>(string path, T value)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        var temp = path + ".tmp";
        File.WriteAllText(temp, JsonSerializer.Serialize(value, Options));
        File.Move(temp, path, true);
    }

    public static AppConfig LoadConfig(string path, out string? warning)
    {
        warning = null;
        try
        {
            return Load<AppConfig>(path)?.Normalize() ?? AppConfig.CreateDefault();
        }
        catch (Exception e) when (e is JsonException or IOException or UnauthorizedAccessException)
        {
            // Keep the unreadable file around instead of overwriting the user's macros.
            try { File.Copy(path, path + ".bak", true); }
            catch (Exception copyError) when (copyError is IOException or UnauthorizedAccessException) { }
            warning = $"Could not read the config, using defaults: {e.Message}";
            return AppConfig.CreateDefault();
        }
    }
}
