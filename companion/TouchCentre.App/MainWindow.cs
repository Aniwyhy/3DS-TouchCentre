using System.Net.Sockets;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Ellipse = Avalonia.Controls.Shapes.Ellipse;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Threading;
using TouchCentre.App.Platform;
using TouchCentre.Core;

namespace TouchCentre.App;

internal sealed class MainWindow : Window
{
    private static readonly string[] Palette =
    [
        "#FFFFFF", "#2FA8E0", "#6CC04A", "#F59B23", "#E8505B", "#8E6CC9", "#1FBFB8", "#F7C72B",
    ];

    private readonly Ellipse _dot = new() { Width = 14, Height = 14, VerticalAlignment = VerticalAlignment.Center };

    private readonly string _configPath = Path.Combine(JsonFile.DefaultDirectory, "config.json");
    private readonly AppConfig _config;
    private readonly PairingManager _pairing = new(Path.Combine(JsonFile.DefaultDirectory, "paired.json"));
    private readonly InputController? _controller;
    private readonly TouchServer? _server;
    private readonly DispatcherTimer _saveTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };

    private readonly TextBlock _status = new() { FontSize = 20, FontWeight = FontWeight.SemiBold };
    private readonly TextBlock _address = new() { Opacity = 0.75, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _pin = new() { FontSize = 28, FontWeight = FontWeight.Bold, LetterSpacing = 4 };
    private readonly TextBlock _problem = new() { Classes = { "problem" }, IsVisible = false };

    public MainWindow()
    {
        Title = "3DS TouchCentre";
        Width = 960;
        Height = 700;
        MinWidth = 820;
        MinHeight = 600;
        Icon = new WindowIcon(AssetLoader.Open(new Uri("avares://TouchCentre/Assets/icon.png")));
        ShowDot();

        _config = JsonFile.LoadConfig(_configPath, out var warning);
        if (warning is not null) ShowProblem(warning);

        var injector = CreateInjector();
        if (injector is null)
        {
            _status.Text = "Unsupported system";
            ShowProblem("TouchCentre can only control Windows and macOS.");
        }
        else
        {
            var gamepad = OperatingSystem.IsWindows() ? new ViGEmGamepad() : null;
            _controller = new InputController(injector, _config, gamepad: gamepad);
            _controller.GamepadModeChanged += on => Dispatcher.UIThread.Post(() => ShowMode(on));
            _server = new TouchServer(_controller, _pairing, _config);
            _server.ClientChanged += name => Dispatcher.UIThread.Post(() => ShowClient(name));
            _server.Error += message => Dispatcher.UIThread.Post(() => ShowProblem(message));
            _server.Log += WriteLog;
        }

        _pairing.PinChanged += () => Dispatcher.UIThread.Post(() => _pin.Text = _pairing.Pin);
        _pin.Text = _pairing.Pin;
        _saveTimer.Tick += (_, _) => SaveNow();

        Content = BuildLayout();
        StartServer();

        Closing += (_, _) =>
        {
            if (_saveTimer.IsEnabled) SaveNow();
            // Release held keys before the process goes away.
            _controller?.ReleaseAll();
        };
    }

    private readonly object _logGate = new();

    private void WriteLog(string message)
    {
        var path = Path.Combine(JsonFile.DefaultDirectory, "connection.log");
        try
        {
            lock (_logGate)
            {
                Directory.CreateDirectory(JsonFile.DefaultDirectory);
                // Start again rather than growing without limit.
                if (new FileInfo(path) is { Exists: true, Length: > 500_000 }) File.Delete(path);
                File.AppendAllText(path, $"{DateTime.Now:HH:mm:ss.fff} {message}{Environment.NewLine}");
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    private static IInputInjector? CreateInjector()
    {
        if (OperatingSystem.IsWindows()) return new WindowsInjector();
        if (OperatingSystem.IsMacOS()) return new MacInjector();
        return null;
    }

    private void StartServer()
    {
        if (_server is null) return;
        try
        {
            _server.Start(_config.Port);
            ShowClient(null);
            var addresses = TouchServer.LocalAddresses().ToList();
            _address.Text = addresses.Count == 0
                ? "No local network found. Connect this computer to the same Wi-Fi as the 3DS."
                : $"This computer: {string.Join(", ", addresses)}  (port {_server.Port})";
        }
        catch (SocketException e)
        {
            _status.Text = "Not listening";
            ShowProblem($"Could not open port {_config.Port}: {e.Message}");
        }

        if (OperatingSystem.IsMacOS() && !MacInjector.HasAccessibilityPermission())
            ShowProblem("Allow TouchCentre under System Settings > Privacy & Security > Accessibility, then restart it. " +
                        "Until then macOS ignores the input.");
    }

    private string? _client;
    private bool _gamepadMode;

    private void ShowClient(string? name)
    {
        _client = name;
        ShowStatus();
    }

    private void ShowMode(bool gamepad)
    {
        _gamepadMode = gamepad;
        ShowStatus();
    }

    private void ShowStatus()
    {
        _status.Text = _client is null ? "Waiting for a 3DS..." : $"Connected to {_client}{(_gamepadMode ? " (controller mode)" : "")}";
        ShowDot();
    }

    // Orange while waiting, green when connected, blue in controller mode.
    private void ShowDot() =>
        _dot.Fill = new SolidColorBrush(Color.Parse(_client is null ? "#F59B23" : _gamepadMode ? "#1AAFE0" : "#6CC04A"));

    private void ShowProblem(string message)
    {
        _problem.Text = message;
        _problem.IsVisible = true;
    }

    private void Edited()
    {
        _saveTimer.Stop();
        _saveTimer.Start();
    }

    private void SaveNow()
    {
        _saveTimer.Stop();
        _server?.UpdateConfig(_config);
        try
        {
            JsonFile.Save(_configPath, _config);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            ShowProblem($"Could not save: {e.Message}");
        }
    }

    private Control BuildLayout()
    {
        var statusRow = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Children = { _dot, _status } };
        var left = new StackPanel
        {
            Spacing = 4,
            VerticalAlignment = VerticalAlignment.Center,
            Children = { statusRow, _address, _problem },
        };
        var right = new Border
        {
            Classes = { "bubble" },
            Margin = new Thickness(16, 0, 0, 0),
            Child = new StackPanel
            {
                Children =
                {
                    new TextBlock { Text = "Pairing PIN", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center },
                    _pin,
                },
            },
        };
        Grid.SetColumn(right, 1);
        var header = new Border
        {
            Classes = { "card" },
            Padding = new Thickness(20, 12),
            Margin = new Thickness(16, 14, 16, 10),
            Child = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { left, right } },
        };

        var tabs = new TabControl
        {
            Margin = new Thickness(12, 0, 12, 4),
            ItemsSource = new[]
            {
                new TabItem { Header = "Touch buttons", Content = BuildDeckTab() },
                new TabItem { Header = "Console buttons", Content = BuildButtonsTab() },
                new TabItem { Header = "Controller", Content = BuildControllerTab() },
                new TabItem { Header = "Pointer and pairing", Content = BuildSettingsTab() },
            },
        };

        var root = new DockPanel();
        DockPanel.SetDock(header, Dock.Top);
        root.Children.Add(header);
        root.Children.Add(tabs);
        return root;
    }

    private static Border Card(Control content) =>
        new() { Classes = { "card" }, Margin = new Thickness(4, 8, 4, 10), Child = content };

    private static Control TwoColumns(Control left, Control right)
    {
        var leftCard = Card(left);
        var rightCard = Card(new ScrollViewer { Content = right });
        Grid.SetColumn(rightCard, 1);
        return new Grid { ColumnDefinitions = new ColumnDefinitions("*,340"), Children = { leftCard, rightCard } };
    }

    private Control BuildDeckTab()
    {
        var grid = new UniformGrid { Columns = 4, Rows = 3, Height = 300, VerticalAlignment = VerticalAlignment.Top };
        var tiles = new Button[AppConfig.DeckSize];
        var heading = new TextBlock { Classes = { "heading" }, TextWrapping = TextWrapping.Wrap };
        var label = new TextBox { PlaceholderText = "Label shown on the 3DS", MaxLength = 20 };
        var colors = new WrapPanel();
        var editor = new ActionEditor();
        var selected = 0;

        void Paint(int i)
        {
            var slot = _config.Deck[i];
            var color = Color.TryParse(slot.Color, out var parsed) ? parsed : Color.Parse(Palette[0]);
            var bright = color.R * 299 + color.G * 587 + color.B * 114 > 175000;
            tiles[i].Background = new SolidColorBrush(color);
            tiles[i].Classes.Set("selected", i == selected);
            tiles[i].Content = new TextBlock
            {
                Text = slot.Label,
                FontWeight = FontWeight.SemiBold,
                Foreground = bright ? new SolidColorBrush(Color.Parse("#454B55")) : Brushes.White,
                TextWrapping = TextWrapping.Wrap,
                TextAlignment = TextAlignment.Center,
            };
        }

        void Select(int i)
        {
            var previous = selected;
            selected = i;
            Paint(previous);
            Paint(i);
            heading.Text = i < 4 ? $"Button {i + 1} (also on the trackpad screen)" : $"Button {i + 1}";
            label.Text = _config.Deck[i].Label;
            editor.Load(_config.Deck[i].Action);
        }

        for (var i = 0; i < tiles.Length; i++)
        {
            var index = i;
            tiles[i] = new Button
            {
                Classes = { "tile" },
                HorizontalAlignment = HorizontalAlignment.Stretch,
                VerticalAlignment = VerticalAlignment.Stretch,
                Margin = new Thickness(1),
            };
            tiles[i].Click += (_, _) => Select(index);
            grid.Children.Add(tiles[i]);
        }

        label.TextChanged += (_, _) =>
        {
            var text = label.Text ?? "";
            if (text == _config.Deck[selected].Label) return;
            _config.Deck[selected].Label = text;
            Paint(selected);
            Edited();
        };

        foreach (var hex in Palette)
        {
            var swatch = new Button
            {
                Classes = { "swatch" },
                Width = 30,
                Height = 30,
                Margin = new Thickness(0, 0, 6, 6),
                Background = new SolidColorBrush(Color.Parse(hex)),
            };
            swatch.Click += (_, _) =>
            {
                _config.Deck[selected].Color = hex;
                Paint(selected);
                Edited();
            };
            colors.Children.Add(swatch);
        }

        editor.Changed += Edited;
        for (var i = 0; i < tiles.Length; i++) Paint(i);
        Select(0);

        return TwoColumns(grid, new StackPanel { Spacing = 8, Children = { heading, label, colors, editor } });
    }

    private Control BuildButtonsTab()
    {
        var buttons = Enum.GetValues<PhysicalButton>();
        var list = new ListBox();
        var heading = new TextBlock { Classes = { "heading" } };
        var note = new TextBlock { TextWrapping = TextWrapping.Wrap, Opacity = 0.65, FontSize = 12 };
        var editor = new ActionEditor();
        var items = new ListBoxItem[buttons.Length];

        string Describe(PhysicalButton button)
        {
            var action = _config.Buttons[button];
            var value = action.Value.ReplaceLineEndings(" / ");
            if (value.Length > 40) value = value[..40] + "...";
            return action.Type == ActionType.None ? $"{button}:  nothing" : $"{button}:  {value}";
        }

        for (var i = 0; i < buttons.Length; i++) items[i] = new ListBoxItem { Content = Describe(buttons[i]) };
        list.ItemsSource = items;

        list.SelectionChanged += (_, _) =>
        {
            if (list.SelectedIndex < 0) return;
            var button = buttons[list.SelectedIndex];
            heading.Text = $"{button} button";
            note.Text = button switch
            {
                PhysicalButton.ZL or PhysicalButton.ZR => "Only on New 3DS and New 2DS models.",
                PhysicalButton.Start or PhysicalButton.Select => "Holding START and SELECT together quits the 3DS app.",
                _ => "",
            };
            editor.Load(_config.Buttons[button]);
        };
        editor.Changed += () =>
        {
            if (list.SelectedIndex < 0) return;
            items[list.SelectedIndex].Content = Describe(buttons[list.SelectedIndex]);
            Edited();
        };
        list.SelectedIndex = 0;

        return TwoColumns(list, new StackPanel { Spacing = 8, Children = { heading, note, editor } });
    }

    private Control BuildControllerTab()
    {
        var panel = new StackPanel { Spacing = 10 };
        panel.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Text = !OperatingSystem.IsWindows() ? "Controller mode is only available on Windows."
                : ViGEmGamepad.IsDriverAvailable()
                    ? "Ready. On the console tap Deck, then Controller. Games see an Xbox 360 controller."
                    : $"Controller mode needs the ViGEmBus driver. Install it from {ViGEmGamepad.DriverUrl} and restart this app.",
        });

        var boxes = new Dictionary<PhysicalButton, ComboBox>();
        var rows = new UniformGrid { Columns = 2, HorizontalAlignment = HorizontalAlignment.Left };
        foreach (var button in Enum.GetValues<PhysicalButton>())
        {
            var box = new ComboBox { ItemsSource = Enum.GetValues<PadControl>(), SelectedItem = _config.Gamepad[button], Width = 130 };
            box.SelectionChanged += (_, _) =>
            {
                if (box.SelectedItem is not PadControl control || control == _config.Gamepad[button]) return;
                _config.Gamepad[button] = control;
                Edited();
            };
            boxes[button] = box;
            rows.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Margin = new Thickness(0, 0, 32, 6),
                Children = { new TextBlock { Text = button.ToString(), Width = 70, VerticalAlignment = VerticalAlignment.Center }, box },
            });
        }

        var letters = new CheckBox { Content = "Match button letters instead of positions" };
        var triggers = new CheckBox { Content = "L and R are the triggers (handy on 3DS and 2DS, which have no ZL/ZR)" };
        letters.IsChecked = _config.Gamepad[PhysicalButton.A] == PadControl.A;
        triggers.IsChecked = _config.Gamepad[PhysicalButton.L] == PadControl.LT;

        void ApplyPreset()
        {
            var preset = GamepadMapping.Create(letters.IsChecked == true, triggers.IsChecked == true);
            foreach (var (button, control) in preset)
            {
                _config.Gamepad[button] = control;
                boxes[button].SelectedItem = control;
            }

            Edited();
        }

        letters.IsCheckedChanged += (_, _) => ApplyPreset();
        triggers.IsCheckedChanged += (_, _) => ApplyPreset();

        panel.Children.Add(letters);
        panel.Children.Add(triggers);
        panel.Children.Add(rows);
        panel.Children.Add(new TextBlock
        {
            TextWrapping = TextWrapping.Wrap,
            Opacity = 0.65,
            Text = "Circle Pad is the left stick. The right stick is the touchscreen, or the C-Stick on New models. " +
                   "The touchscreen also has LT, RT, LB, RB, L3, R3 and Guide.",
        });
        return Card(new ScrollViewer { Content = panel });
    }

    private Control BuildSettingsTab()
    {
        var pointer = _config.Pointer;
        var panel = new StackPanel { Spacing = 10, MaxWidth = 520, HorizontalAlignment = HorizontalAlignment.Left };

        void AddSlider(string name, double min, double max, double value, Action<double> set)
        {
            var text = new TextBlock { Text = $"{name}: {value:0.0}" };
            var slider = new Slider { Minimum = min, Maximum = max, Value = value, Width = 360, HorizontalAlignment = HorizontalAlignment.Left };
            slider.ValueChanged += (_, e) =>
            {
                set(e.NewValue);
                text.Text = $"{name}: {e.NewValue:0.0}";
                Edited();
            };
            panel.Children.Add(new StackPanel { Children = { text, slider } });
        }

        void AddCheck(string name, bool value, Action<bool> set)
        {
            var box = new CheckBox { Content = name, IsChecked = value };
            box.IsCheckedChanged += (_, _) =>
            {
                set(box.IsChecked == true);
                Edited();
            };
            panel.Children.Add(box);
        }

        void AddStick(string name, StickMode value, Action<StickMode> set)
        {
            var box = new ComboBox { ItemsSource = Enum.GetValues<StickMode>(), SelectedItem = value, Width = 160 };
            box.SelectionChanged += (_, _) =>
            {
                if (box.SelectedItem is not StickMode mode) return;
                set(mode);
                Edited();
            };
            panel.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal,
                Spacing = 10,
                Children = { new TextBlock { Text = name, Width = 190, VerticalAlignment = VerticalAlignment.Center }, box },
            });
        }

        AddSlider("Pointer speed", 0.5, 6, pointer.Sensitivity, v => pointer.Sensitivity = v);
        AddSlider("Acceleration", 0, 2, pointer.Acceleration, v => pointer.Acceleration = v);
        AddSlider("Scroll speed", 0.2, 4, pointer.ScrollSpeed, v => pointer.ScrollSpeed = v);
        AddSlider("Stick speed", 0.2, 3, pointer.StickSpeed, v => pointer.StickSpeed = v);
        AddCheck("Tap to click (tap, then touch and drag to drag)", pointer.TapToClick, v => pointer.TapToClick = v);
        AddCheck("Natural scrolling (content follows the stylus)", pointer.NaturalScroll, v => pointer.NaturalScroll = v);
        AddStick("Circle Pad", pointer.CirclePad, v => pointer.CirclePad = v);
        AddStick("C-Stick (New models)", pointer.CStick, v => pointer.CStick = v);

        var forget = new Button { Content = "Unpair all consoles" };
        forget.Click += (_, _) =>
        {
            try
            {
                _pairing.ForgetAll();
                _server?.DisconnectClient();
                forget.Content = "All consoles unpaired";
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                ShowProblem($"Could not save: {e.Message}");
            }
        };
        panel.Children.Add(forget);

        return Card(new ScrollViewer { Content = panel });
    }
}
