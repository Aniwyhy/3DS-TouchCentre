using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using TouchCentre.Core;
using Key = Avalonia.Input.Key;

namespace TouchCentre.App;

/// <summary>Edits one ActionBinding: its type, its value and, for shortcuts, key recording.</summary>
internal sealed class ActionEditor : StackPanel
{
    private static readonly (ActionType Type, string Name, string Hint)[] Types =
    [
        (ActionType.None, "Nothing", ""),
        (ActionType.Shortcut, "Keyboard shortcut", "For example mod+shift+s. \"mod\" is Ctrl on Windows and Command on Mac."),
        (ActionType.Mouse, "Mouse button", "left, right, middle, back or forward"),
        (ActionType.Macro, "Macro", "One step per line: ctrl+c, text Hello, wait 200, click left, down shift, up shift, open https://example.com"),
        (ActionType.Text, "Type text", "The text is typed exactly as written."),
        (ActionType.Open, "Open app, file or URL", "A full path, a URL or an application name."),
    ];

    private readonly ComboBox _type = new() { HorizontalAlignment = HorizontalAlignment.Stretch };
    private readonly TextBox _value = new() { TextWrapping = TextWrapping.Wrap };
    private readonly ToggleButton _record = new() { Content = "Record shortcut" };
    private readonly TextBlock _hint = new() { TextWrapping = TextWrapping.Wrap, Opacity = 0.65, FontSize = 12 };
    private readonly TextBlock _error = new() { TextWrapping = TextWrapping.Wrap, Foreground = Brushes.Orange };

    private ActionBinding _binding = new();
    private bool _loading;

    public event Action? Changed;

    public ActionEditor()
    {
        Spacing = 8;
        _type.ItemsSource = Types.Select(t => t.Name).ToArray();
        Children.Add(new TextBlock { Text = "When pressed" });
        Children.Add(_type);
        Children.Add(_value);
        Children.Add(_record);
        Children.Add(_hint);
        Children.Add(_error);

        _type.SelectionChanged += (_, _) =>
        {
            if (_loading || _type.SelectedIndex < 0) return;
            var type = Types[_type.SelectedIndex].Type;
            if (type == _binding.Type) return;
            _binding.Type = type;
            _binding.Value = type == ActionType.Mouse ? "left" : "";
            Load(_binding);
            Changed?.Invoke();
        };
        _value.TextChanged += (_, _) =>
        {
            // TextChanged is raised late, so compare instead of relying on the loading flag.
            var text = _value.Text ?? "";
            if (_loading || text == _binding.Value) return;
            _binding.Value = text;
            _error.Text = _binding.Validate() ?? "";
            Changed?.Invoke();
        };
        _record.IsCheckedChanged += (_, _) =>
        {
            _record.Content = _record.IsChecked == true ? "Press the keys now..." : "Record shortcut";
            if (_record.IsChecked == true) _record.Focus();
        };
        _record.LostFocus += (_, _) => _record.IsChecked = false;
        _record.AddHandler(KeyDownEvent, OnRecordKey, RoutingStrategies.Tunnel);
        // Without this, releasing Space or Enter would toggle the button again.
        _record.AddHandler(KeyUpEvent, (_, e) => e.Handled = true, RoutingStrategies.Tunnel);
    }

    public void Load(ActionBinding binding)
    {
        _loading = true;
        _binding = binding;
        var index = Array.FindIndex(Types, t => t.Type == binding.Type);
        _type.SelectedIndex = index;
        _value.AcceptsReturn = binding.Type is ActionType.Macro or ActionType.Text;
        _value.MinHeight = _value.AcceptsReturn ? 130 : 0;
        _value.Text = binding.Value;
        _value.IsVisible = binding.Type != ActionType.None;
        _record.IsVisible = binding.Type == ActionType.Shortcut;
        _record.IsChecked = false;
        _hint.Text = Types[index].Hint;
        _error.Text = binding.Validate() ?? "";
        _loading = false;
    }

    private void OnRecordKey(object? sender, KeyEventArgs e)
    {
        if (_record.IsChecked != true) return;
        e.Handled = true;
        if (e.Key is Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or
            Key.LeftAlt or Key.RightAlt or Key.LWin or Key.RWin) return;

        var name = NameOf(e.Key);
        if (name is null)
        {
            _error.Text = $"Cannot record {e.Key}; type the shortcut instead.";
            return;
        }

        var parts = new List<string>();
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control)) parts.Add("ctrl");
        if (e.KeyModifiers.HasFlag(KeyModifiers.Alt)) parts.Add("alt");
        if (e.KeyModifiers.HasFlag(KeyModifiers.Shift)) parts.Add("shift");
        if (e.KeyModifiers.HasFlag(KeyModifiers.Meta)) parts.Add(OperatingSystem.IsMacOS() ? "cmd" : "win");
        parts.Add(name);

        _binding.Value = string.Join('+', parts);
        Load(_binding);
        Changed?.Invoke();
    }

    private static string? NameOf(Key key)
    {
        if (key is >= Key.A and <= Key.Z) return key.ToString().ToLowerInvariant();
        if (key is >= Key.D0 and <= Key.D9) return ((int)(key - Key.D0)).ToString();
        if (key is >= Key.NumPad0 and <= Key.NumPad9) return ((int)(key - Key.NumPad0)).ToString();
        if (key is >= Key.F1 and <= Key.F20) return key.ToString().ToLowerInvariant();
        return key switch
        {
            Key.Enter => "enter",
            Key.Escape => "esc",
            Key.Tab => "tab",
            Key.Space => "space",
            Key.Back => "backspace",
            Key.Delete => "delete",
            Key.Insert => "insert",
            Key.Home => "home",
            Key.End => "end",
            Key.PageUp => "pageup",
            Key.PageDown => "pagedown",
            Key.Up => "up",
            Key.Down => "down",
            Key.Left => "left",
            Key.Right => "right",
            Key.CapsLock => "capslock",
            Key.PrintScreen => "printscreen",
            Key.OemMinus => "-",
            Key.OemPlus => "=",
            Key.OemOpenBrackets => "[",
            Key.OemCloseBrackets => "]",
            Key.OemPipe => "\\",
            Key.OemSemicolon => ";",
            Key.OemQuotes => "'",
            Key.OemComma => ",",
            Key.OemPeriod => ".",
            Key.OemQuestion => "/",
            Key.OemTilde => "`",
            Key.VolumeUp => "volumeup",
            Key.VolumeDown => "volumedown",
            Key.VolumeMute => "mute",
            Key.MediaPlayPause => "playpause",
            Key.MediaNextTrack => "nexttrack",
            Key.MediaPreviousTrack => "prevtrack",
            _ => null,
        };
    }
}
