using System.Net;
using System.Net.Sockets;
using System.Text;
using TouchCentre.Core;

namespace TouchCentre.Tests;

internal sealed class FakeInjector : IInputInjector
{
    private readonly List<string> _log = [];

    public string[] Log
    {
        get { lock (_log) return _log.ToArray(); }
    }

    private void Add(string entry)
    {
        lock (_log) _log.Add(entry);
    }

    public void MoveMouse(int dx, int dy) => Add($"move {dx} {dy}");
    public void Scroll(int dx, int dy) => Add($"scroll {dx} {dy}");
    public void Button(MouseButton button, bool down) => Add($"{button} {(down ? "down" : "up")}");
    public void Key(Key key, bool down) => Add($"{key} {(down ? "down" : "up")}");
    public void TypeText(string text) => Add($"text {text}");
    public void Open(string target) => Add($"open {target}");

    public async Task WaitFor(string entry)
    {
        for (var i = 0; i < 300 && !Log.Contains(entry); i++) await Task.Delay(10);
        Assert.Contains(entry, Log);
    }
}

public class ParsingTests
{
    [Fact]
    public void ParsesChords()
    {
        Assert.True(KeyNames.TryParseChord("Ctrl + shift+S", out var keys, out _));
        Assert.Equal([Key.Ctrl, Key.Shift, Key.S], keys);
        Assert.False(KeyNames.TryParseChord("ctrl+nope", out _, out var error));
        Assert.Contains("nope", error);
        Assert.False(KeyNames.TryParseChord("", out _, out _));
    }

    [Fact]
    public void ParsesMacros()
    {
        Assert.True(Macro.TryParse("# note\nctrl+c\ntext a; b \nwait 20\nclick right\ndown shift\nup shift\nup", out var steps, out _));
        Assert.Equal(7, steps.Count);
        Assert.Equal(new TextStep("a; b "), steps[1]);
        Assert.Equal([Key.Up], Assert.IsType<ChordStep>(steps[6]).Keys);

        Assert.False(Macro.TryParse("ctrl+c\nwait forever", out _, out var error));
        Assert.StartsWith("Line 2", error);
    }

    [Fact]
    public void DefaultConfigIsValidAndSurvivesSaving()
    {
        var config = AppConfig.CreateDefault();
        Assert.All(config.Buttons.Values, b => Assert.Null(b.Validate()));
        Assert.All(config.Deck, s => Assert.Null(s.Action.Validate()));

        var directory = Directory.CreateTempSubdirectory();
        try
        {
            var path = Path.Combine(directory.FullName, "config.json");
            JsonFile.Save(path, config);
            var loaded = JsonFile.LoadConfig(path, out var warning);
            Assert.Null(warning);
            Assert.Equal("Copy", loaded.Deck[0].Label);
            Assert.Equal(ActionType.Mouse, loaded.Buttons[PhysicalButton.L].Type);

            File.WriteAllText(path, "{ broken");
            JsonFile.LoadConfig(path, out warning);
            Assert.NotNull(warning);
            Assert.True(File.Exists(path + ".bak"));
        }
        finally
        {
            directory.Delete(true);
        }
    }

    [Fact]
    public void LayoutCannotBeInjectedThroughLabels()
    {
        var config = AppConfig.CreateDefault();
        config.Deck[0].Label = "a\nDENY x";
        config.Deck[0].Color = "red";
        var layout = TouchServer.BuildLayout(config);
        Assert.Contains("BTN 0 303846 aDENY x\n", layout);
        Assert.Equal(AppConfig.DeckSize + 2, layout.Count(c => c == '\n'));
    }

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("192.168.1.20", true)]
    [InlineData("10.1.2.3", true)]
    [InlineData("172.31.0.1", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("8.8.8.8", false)]
    public void OnlyLocalAddressesAreAccepted(string address, bool expected) =>
        Assert.Equal(expected, TouchServer.IsLocal(IPAddress.Parse(address)));

    [Fact]
    public void WrongPinsLockPairing()
    {
        long now = 0;
        var pairing = new PairingManager(clock: () => now);
        var first = pairing.Pin;
        for (var i = 0; i < 5; i++) Assert.Null(pairing.TryPair("nope"));
        Assert.True(pairing.IsLockedOut);
        Assert.Null(pairing.TryPair(pairing.Pin));

        now = 31_000;
        var token = pairing.TryPair(pairing.Pin);
        Assert.NotNull(token);
        Assert.True(pairing.IsKnownToken(token));
        Assert.False(pairing.IsKnownToken("-"));
        Assert.NotEqual("", first);
    }
}

public class ControllerTests
{
    private long _now = 10_000;
    private readonly FakeInjector _input = new();

    private InputController Create(Action<AppConfig>? change = null)
    {
        var config = AppConfig.CreateDefault();
        change?.Invoke(config);
        return new InputController(_input, config, () => _now);
    }

    [Fact]
    public async Task TapClicksWithoutMovingThePointer()
    {
        await using var controller = Create();
        controller.Touch('P', 100, 100);
        _now += 50;
        controller.Touch('P', 102, 101);
        controller.TouchEnd();
        Assert.Equal(["Left down", "Left up"], _input.Log);
    }

    [Fact]
    public async Task SwipeMovesAndDoesNotClick()
    {
        await using var controller = Create(c => { c.Pointer.Sensitivity = 1; c.Pointer.Acceleration = 0; });
        controller.Touch('P', 100, 100);
        _now += 16;
        controller.Touch('P', 120, 90);
        controller.TouchEnd();
        Assert.Equal(["move 20 -10"], _input.Log);
    }

    [Fact]
    public async Task TapThenDragHoldsTheLeftButton()
    {
        await using var controller = Create(c => { c.Pointer.Sensitivity = 1; c.Pointer.Acceleration = 0; });
        controller.Touch('P', 100, 100);
        controller.TouchEnd();
        _now += 100;
        controller.Touch('P', 100, 100);
        _now += 16;
        controller.Touch('P', 130, 100);
        controller.TouchEnd();
        Assert.Equal(["Left down", "Left up", "Left down", "move 30 0", "Left up"], _input.Log);
    }

    [Fact]
    public async Task ScrollStripFollowsNaturalSetting()
    {
        await using var controller = Create(c => c.Pointer.NaturalScroll = false);
        controller.Touch('S', 300, 100);
        controller.Touch('S', 300, 120);
        controller.TouchEnd();
        Assert.Equal(["scroll 0 -120"], _input.Log);
    }

    [Fact]
    public async Task SharedButtonIsReleasedOnlyByTheLastHolder()
    {
        await using var controller = Create();
        controller.SetButtonMask(1 << (int)PhysicalButton.A);
        controller.SetButtonMask((1 << (int)PhysicalButton.A) | (1 << (int)PhysicalButton.L));
        controller.SetButtonMask(1 << (int)PhysicalButton.L);
        Assert.Equal(["Left down"], _input.Log);
        controller.SetButtonMask(0);
        Assert.Equal(["Left down", "Left up"], _input.Log);
    }

    [Fact]
    public async Task ConfigChangeWhileHeldStillReleasesTheOldKeys()
    {
        await using var controller = Create();
        controller.VirtualButton(0, true);
        var changed = AppConfig.CreateDefault();
        changed.Deck[0].Action = new ActionBinding { Type = ActionType.Shortcut, Value = "f5" };
        controller.UpdateConfig(changed);
        controller.VirtualButton(0, false);
        Assert.DoesNotContain("F5 down", _input.Log);
        Assert.Equal(4, _input.Log.Length);
        Assert.Equal("C up", _input.Log[2]);
    }

    [Fact]
    public async Task HeldShortcutRepeatsAndReleaseAllLetsGo()
    {
        await using var controller = Create();
        controller.SetButtonMask(1 << (int)PhysicalButton.Down);
        _now += 500;
        controller.Tick();
        Assert.Equal(["Down down", "Down down"], _input.Log);
        controller.ReleaseAll();
        Assert.Equal("Down up", _input.Log[^1]);
    }

    [Fact]
    public async Task CirclePadMovesThePointerUpForPositiveY()
    {
        await using var controller = Create();
        controller.Sticks(0, 150, 0, 0);
        _now += 20;
        controller.Tick();
        Assert.Equal(["move 0 -22"], _input.Log);
    }

    [Fact]
    public async Task RunsMacrosAndReleasesKeysLeftDown()
    {
        await using var controller = Create(c => c.Deck[0].Action = new ActionBinding
        {
            Type = ActionType.Macro,
            Value = "down shift\ntext hi\nclick left",
        });
        controller.VirtualButton(0, true);
        controller.VirtualButton(0, false);
        await _input.WaitFor("Shift up");
        Assert.Equal(["Shift down", "text hi", "Left down", "Left up", "Shift up"], _input.Log);
    }
}

public class ServerTests
{
    private sealed class Console3ds : IAsyncDisposable
    {
        private readonly TcpClient _client = new();
        private StreamReader _reader = null!;

        public async Task Connect(int port)
        {
            await _client.ConnectAsync(IPAddress.Loopback, port);
            _reader = new StreamReader(_client.GetStream(), Encoding.UTF8);
        }

        public async Task Send(string line) =>
            await _client.GetStream().WriteAsync(Encoding.UTF8.GetBytes(line + "\n"));

        public async Task<string?> Read() =>
            await _reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(5));

        public ValueTask DisposeAsync()
        {
            _client.Dispose();
            return ValueTask.CompletedTask;
        }
    }

    [Fact]
    public async Task PairsSendsLayoutForwardsInputAndReleasesOnDisconnect()
    {
        var input = new FakeInjector();
        var config = AppConfig.CreateDefault();
        var pairing = new PairingManager();
        await using var controller = new InputController(input, config);
        await using var server = new TouchServer(controller, pairing, config);
        server.Start(0, enableDiscovery: false);

        string token;
        await using (var console = new Console3ds())
        {
            await console.Connect(server.Port);
            await console.Send("HELLO 1 - New 2DS XL");
            Assert.Equal("NEEDPIN", await console.Read());
            await console.Send("PIN wrong!");
            Assert.Equal("NEEDPIN", await console.Read());
            await console.Send($"PIN {pairing.Pin}");
            var reply = await console.Read();
            Assert.StartsWith("TOKEN ", reply);
            token = reply![6..];
            Assert.StartsWith("OK ", await console.Read());
            Assert.Equal("CFG", await console.Read());
            Assert.Equal("BTN 0 2D5B8C Copy", await console.Read());
            while (await console.Read() != "END") { }

            await console.Send("garbage");
            await console.Send("V 100 1");
            await input.WaitFor("Left down");

            config.Deck[0].Label = "Renamed";
            server.UpdateConfig(config);
            Assert.Equal("CFG", await console.Read());
            Assert.Equal("BTN 0 2D5B8C Renamed", await console.Read());
        }

        // The console vanished while holding the button.
        await input.WaitFor("Left up");

        await using var again = new Console3ds();
        await again.Connect(server.Port);
        await again.Send($"HELLO 1 {token} 3DS");
        Assert.StartsWith("OK ", await again.Read());
    }

    [Fact]
    public async Task UnpairedConsoleCannotSendInput()
    {
        var input = new FakeInjector();
        var config = AppConfig.CreateDefault();
        await using var controller = new InputController(input, config);
        await using var server = new TouchServer(controller, new PairingManager(), config);
        server.Start(0, enableDiscovery: false);

        await using var console = new Console3ds();
        await console.Connect(server.Port);
        await console.Send("HELLO 1 forged 3DS");
        Assert.Equal("NEEDPIN", await console.Read());
        await console.Send("V 100 1");
        Assert.Null(await console.Read());
        Assert.Empty(input.Log);
    }
}

internal sealed class FakeGamepad : IGamepad
{
    public bool Connected;
    public string? Fail;
    public GamepadState State;

    public void Connect()
    {
        if (Fail is not null) throw new InvalidOperationException(Fail);
        Connected = true;
    }

    public void Submit(GamepadState state) => State = state;

    public void Disconnect() => Connected = false;
}

public class GamepadTests
{
    private readonly FakeInjector _input = new();
    private readonly FakeGamepad _pad = new();

    private InputController Create() => new(_input, AppConfig.CreateDefault(), () => 0, _pad);

    private static uint Bit(PhysicalButton button) => 1u << (int)button;

    [Fact]
    public async Task MapsByPositionAndSendsNothingToKeyboardOrMouse()
    {
        await using var controller = Create();
        Assert.Null(controller.SetGamepadMode(true));
        controller.SetButtonMask(Bit(PhysicalButton.A) | Bit(PhysicalButton.L));
        controller.VirtualButton(InputController.FirstPadButton, true);
        controller.VirtualButton(0, true);
        controller.Sticks(145, 0, 0, -145);
        controller.Tick();

        Assert.Equal(PadButtons.B | PadButtons.LB, _pad.State.Buttons);
        Assert.Equal(255, _pad.State.LeftTrigger);
        Assert.Equal(short.MaxValue, _pad.State.LeftX);
        Assert.Equal(-short.MaxValue, _pad.State.RightY);
        Assert.Empty(_input.Log);
    }

    [Fact]
    public async Task TouchStickOverridesCStickUntilLifted()
    {
        await using var controller = Create();
        controller.SetGamepadMode(true);
        controller.TouchStick(0, 100);
        Assert.Equal(short.MaxValue, _pad.State.RightY);
        controller.TouchEnd();
        Assert.Equal(0, _pad.State.RightY);
    }

    [Fact]
    public async Task LeavingTheModeUnplugsAndSwitchingReleasesMouse()
    {
        await using var controller = Create();
        controller.SetButtonMask(Bit(PhysicalButton.L));
        controller.SetGamepadMode(true);
        Assert.Equal(["Left down", "Left up"], _input.Log);
        Assert.True(_pad.Connected);
        controller.ReleaseAll();
        Assert.False(_pad.Connected);
    }

    [Fact]
    public async Task ReportsWhyTheControllerCannotStart()
    {
        _pad.Fail = "no driver";
        await using var controller = Create();
        Assert.Equal("no driver", controller.SetGamepadMode(true));
        controller.SetButtonMask(Bit(PhysicalButton.L));
        Assert.Equal(["Left down"], _input.Log);
    }

    [Fact]
    public void DiagonalSticksStayInsideTheCircle()
    {
        var (x, y) = GamepadMapping.Axis(145, 145, 145);
        Assert.Equal(x, y);
        Assert.InRange(x, 23000, 23300);
    }
}
