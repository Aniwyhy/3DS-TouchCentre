using System.Threading.Channels;

namespace TouchCentre.Core;

/// <summary>Platform specific input synthesis.</summary>
public interface IInputInjector
{
    void MoveMouse(int dx, int dy);

    /// <summary>120 units are one wheel notch. Positive y scrolls up, positive x scrolls right.</summary>
    void Scroll(int dx, int dy);

    void Button(MouseButton button, bool down);

    void Key(Key key, bool down);

    void TypeText(string text);

    void Open(string target);
}

/// <summary>
/// Turns raw 3DS state into input events: gestures, button bindings, sticks and macros.
/// All public members are thread safe.
/// </summary>
public sealed class InputController : IAsyncDisposable
{
    public const int VirtualLeftClick = 100;
    public const int VirtualRightClick = 101;
    public const int FirstPadButton = 200;

    private const double CircleMax = 145;
    private const double TouchStickMax = 100;

    private const int TapMaxMs = 220;
    private const int TapDragWindowMs = 250;
    private const double TapSlop = 7;
    private const int RepeatDelayMs = 450;
    private const int RepeatIntervalMs = 45;
    private const int MaxQueuedMacros = 8;
    private const double ScrollUnitsPerPixel = 6;
    private const double StickMax = 150;
    private const double StickDeadzone = 18;
    private const double StickPointerPxPerSecond = 1100;
    private const double StickScrollUnitsPerSecond = 1800;

    private readonly IInputInjector _injector;
    private readonly Func<long> _clock;
    private readonly object _gate = new();

    private AppConfig _config;
    private readonly IGamepad? _gamepad;
    private bool _gamepadMode;
    private uint _padTouch;
    private (int X, int Y) _touchStick;
    private GamepadState _lastPadState;

    public event Action<bool>? GamepadModeChanged;

    // Reference counted, so two bindings holding the same key do not release each other early.
    private readonly Dictionary<Key, int> _keys = new();
    private readonly Dictionary<MouseButton, int> _buttons = new();

    // What each held source pressed, remembered so a config change cannot strand a key.
    private readonly Dictionary<int, Held> _held = new();
    private uint _mask;

    private char _area;
    private double _startX, _startY, _lastX, _lastY, _travel;
    private long _touchStart;
    private long _lastTapEnd = long.MinValue / 2;
    private bool _dragCandidate, _dragging;

    private double _moveX, _moveY, _scrollX, _scrollY;
    private int _circleX, _circleY, _cstickX, _cstickY;
    private long _lastTick;

    private readonly Channel<List<MacroStep>> _macros =
        Channel.CreateBounded<List<MacroStep>>(new BoundedChannelOptions(MaxQueuedMacros) { FullMode = BoundedChannelFullMode.DropWrite });
    private readonly CancellationTokenSource _shutdown = new();
    private CancellationTokenSource _macroCancel = new();
    private readonly Task _macroWorker;

    public event Action<string>? Error;

    private sealed class Held
    {
        public Key[] Keys = [];
        public MouseButton? Button;
        public long NextRepeat;
    }

    public InputController(IInputInjector injector, AppConfig config, Func<long>? clock = null, IGamepad? gamepad = null)
    {
        _gamepad = gamepad;
        _injector = injector;
        _config = config.Clone().Normalize();
        _clock = clock ?? (() => Environment.TickCount64);
        _lastTick = _clock();
        _macroWorker = Task.Run(RunMacrosAsync);
    }

    public void UpdateConfig(AppConfig config)
    {
        lock (_gate)
        {
            _config = config.Clone().Normalize();
            SubmitPad();
        }
    }

    // ----- Controller mode -----

    /// <summary>Switches between trackpad and controller. Returns why it failed, or null.</summary>
    public string? SetGamepadMode(bool on)
    {
        lock (_gate)
        {
            if (on == _gamepadMode) return null;
        }

        ReleaseAll();
        if (!on) return null;
        lock (_gate)
        {
            if (_gamepad is null) return "Controller mode needs the Windows companion app";
            try
            {
                _gamepad.Connect();
            }
            catch (InvalidOperationException e)
            {
                return e.Message;
            }

            _gamepadMode = true;
            _lastPadState = default;
        }

        GamepadModeChanged?.Invoke(true);
        return null;
    }

    /// <summary>The touchscreen right stick, each axis from -100 to 100, up positive.</summary>
    public void TouchStick(int x, int y)
    {
        lock (_gate)
        {
            _touchStick = (x, y);
            SubmitPad();
        }
    }

    private void SubmitPad()
    {
        if (!_gamepadMode) return;
        var held = new List<PadControl>();
        foreach (var button in Enum.GetValues<PhysicalButton>())
            if ((_mask & (1u << (int)button)) != 0) held.Add(_config.Gamepad[button]);
        for (var i = 0; i < GamepadMapping.TouchButtons.Length; i++)
            if ((_padTouch & (1u << i)) != 0) held.Add(GamepadMapping.TouchButtons[i]);

        var right = _touchStick != default
            ? GamepadMapping.Axis(_touchStick.X, _touchStick.Y, TouchStickMax)
            : GamepadMapping.Axis(_cstickX, _cstickY, CircleMax);
        var state = GamepadMapping.Compose(held, GamepadMapping.Axis(_circleX, _circleY, CircleMax), right);
        if (state == _lastPadState) return;
        _lastPadState = state;
        _gamepad!.Submit(state);
    }

    // ----- Touch -----

    public void Touch(char area, int x, int y)
    {
        lock (_gate)
        {
            var now = _clock();
            if (_area != area)
            {
                if (_area != '\0') EndTouch(now);
                _area = area;
                _startX = _lastX = x;
                _startY = _lastY = y;
                _travel = 0;
                _touchStart = now;
                _moveX = _moveY = 0;
                _dragCandidate = area == 'P' && _config.Pointer.TapToClick && now - _lastTapEnd <= TapDragWindowMs;
                return;
            }

            double dx = x - _lastX, dy = y - _lastY;
            _lastX = x;
            _lastY = y;
            _travel = Math.Max(_travel, Math.Sqrt(Math.Pow(x - _startX, 2) + Math.Pow(y - _startY, 2)));

            var settings = _config.Pointer;
            if (area == 'S')
            {
                var direction = settings.NaturalScroll ? 1 : -1;
                AccumulateScroll(0, dy * direction * ScrollUnitsPerPixel * settings.ScrollSpeed);
                return;
            }

            // Hold small jitters back so a tap does not nudge the pointer off its target.
            if (_travel <= TapSlop && now - _touchStart <= TapMaxMs) return;

            if (_dragCandidate && !_dragging && _travel > TapSlop)
            {
                _dragging = true;
                PressButton(MouseButton.Left);
            }

            var distance = Math.Sqrt(dx * dx + dy * dy);
            var gain = settings.Sensitivity * (1 + settings.Acceleration * Math.Min(distance / 8, 3));
            AccumulateMove(dx * gain, dy * gain);
        }
    }

    public void TouchEnd()
    {
        lock (_gate)
        {
            _touchStick = default;
            SubmitPad();
            EndTouch(_clock());
        }
    }

    private void EndTouch(long now)
    {
        if (_area == 'P')
        {
            if (_dragging)
            {
                _dragging = false;
                ReleaseButton(MouseButton.Left);
            }
            else if (_config.Pointer.TapToClick && now - _touchStart <= TapMaxMs && _travel <= TapSlop)
            {
                PressButton(MouseButton.Left);
                ReleaseButton(MouseButton.Left);
                _lastTapEnd = now;
            }
        }

        _area = '\0';
        _dragCandidate = false;
    }

    // ----- Buttons -----

    public void SetButtonMask(uint mask)
    {
        lock (_gate)
        {
            if (_gamepadMode)
            {
                _mask = mask;
                SubmitPad();
                return;
            }

            foreach (var button in Enum.GetValues<PhysicalButton>())
            {
                var bit = 1u << (int)button;
                if ((mask & bit) == (_mask & bit)) continue;
                var source = 1000 + (int)button;
                if ((mask & bit) != 0) Press(source, _config.Buttons[button]);
                else Release(source);
            }

            _mask = mask;
        }
    }

    public void VirtualButton(int id, bool down)
    {
        lock (_gate)
        {
            var pad = id - FirstPadButton;
            if (pad >= 0 && pad < GamepadMapping.TouchButtons.Length)
            {
                _padTouch = down ? _padTouch | (1u << pad) : _padTouch & ~(1u << pad);
                SubmitPad();
                return;
            }

            if (_gamepadMode) return;

            ActionBinding binding;
            if (id == VirtualLeftClick) binding = new ActionBinding { Type = ActionType.Mouse, Value = "left" };
            else if (id == VirtualRightClick) binding = new ActionBinding { Type = ActionType.Mouse, Value = "right" };
            else if (id >= 0 && id < _config.Deck.Count) binding = _config.Deck[id].Action;
            else return;

            if (down) Press(id, binding);
            else Release(id);
        }
    }

    private void Press(int source, ActionBinding binding)
    {
        if (_held.ContainsKey(source) || binding.Validate() is not null) return;

        switch (binding.Type)
        {
            case ActionType.Shortcut:
                KeyNames.TryParseChord(binding.Value, out var keys, out _);
                foreach (var key in keys) PressKey(key);
                _held[source] = new Held { Keys = keys, NextRepeat = _clock() + RepeatDelayMs };
                break;
            case ActionType.Mouse:
                var button = Enum.Parse<MouseButton>(binding.Value, true);
                PressButton(button);
                _held[source] = new Held { Button = button };
                break;
            case ActionType.Macro:
                Core.Macro.TryParse(binding.Value, out var steps, out _);
                _macros.Writer.TryWrite(steps);
                break;
            case ActionType.Text:
                if (binding.Value.Length > 0) _macros.Writer.TryWrite([new TextStep(binding.Value)]);
                break;
            case ActionType.Open:
                _macros.Writer.TryWrite([new OpenStep(binding.Value.Trim())]);
                break;
        }
    }

    private void Release(int source)
    {
        if (!_held.Remove(source, out var held)) return;
        for (var i = held.Keys.Length - 1; i >= 0; i--) ReleaseKey(held.Keys[i]);
        if (held.Button is { } button) ReleaseButton(button);
    }

    private void PressKey(Key key)
    {
        var count = _keys.GetValueOrDefault(key);
        _keys[key] = count + 1;
        if (count == 0) _injector.Key(key, true);
    }

    private void ReleaseKey(Key key)
    {
        if (!_keys.TryGetValue(key, out var count)) return;
        if (count > 1)
        {
            _keys[key] = count - 1;
            return;
        }

        _keys.Remove(key);
        _injector.Key(key, false);
    }

    private void PressButton(MouseButton button)
    {
        var count = _buttons.GetValueOrDefault(button);
        _buttons[button] = count + 1;
        if (count == 0) _injector.Button(button, true);
    }

    private void ReleaseButton(MouseButton button)
    {
        if (!_buttons.TryGetValue(button, out var count)) return;
        if (count > 1)
        {
            _buttons[button] = count - 1;
            return;
        }

        _buttons.Remove(button);
        _injector.Button(button, false);
    }

    // ----- Sticks and key repeat -----

    public void Sticks(int circleX, int circleY, int cstickX, int cstickY)
    {
        lock (_gate)
        {
            _circleX = circleX;
            _circleY = circleY;
            _cstickX = cstickX;
            _cstickY = cstickY;
            SubmitPad();
        }
    }

    /// <summary>Call regularly (about every 10 ms) while a session is live.</summary>
    public void Tick()
    {
        lock (_gate)
        {
            var now = _clock();
            var seconds = Math.Clamp(now - _lastTick, 0, 50) / 1000.0;
            _lastTick = now;
            if (_gamepadMode) return;

            ApplyStick(_config.Pointer.CirclePad, _circleX, _circleY, seconds);
            ApplyStick(_config.Pointer.CStick, _cstickX, _cstickY, seconds);

            foreach (var held in _held.Values)
            {
                if (held.Keys.Length == 0 || now < held.NextRepeat) continue;
                held.NextRepeat = now + RepeatIntervalMs;
                var key = held.Keys[^1];
                if (!KeyNames.IsModifier(key) && key is not (Key.Mute or Key.PlayPause or Key.NextTrack or Key.PrevTrack))
                    _injector.Key(key, true);
            }
        }
    }

    private void ApplyStick(StickMode mode, int x, int y, double seconds)
    {
        if (mode == StickMode.Off) return;
        var length = Math.Sqrt((double)x * x + (double)y * y);
        if (length <= StickDeadzone) return;

        // Squared response: fine control near the centre, fast at the rim.
        var amount = Math.Min((length - StickDeadzone) / (StickMax - StickDeadzone), 1);
        var scale = amount * amount * _config.Pointer.StickSpeed * seconds / length;

        // The 3DS reports up as positive; screen coordinates grow downwards.
        if (mode == StickMode.Pointer)
            AccumulateMove(x * scale * StickPointerPxPerSecond, -y * scale * StickPointerPxPerSecond);
        else
            AccumulateScroll(x * scale * StickScrollUnitsPerSecond, y * scale * StickScrollUnitsPerSecond);
    }

    private void AccumulateMove(double dx, double dy)
    {
        _moveX += dx;
        _moveY += dy;
        int wholeX = (int)_moveX, wholeY = (int)_moveY;
        if (wholeX == 0 && wholeY == 0) return;
        _moveX -= wholeX;
        _moveY -= wholeY;
        _injector.MoveMouse(wholeX, wholeY);
    }

    private void AccumulateScroll(double dx, double dy)
    {
        _scrollX += dx;
        _scrollY += dy;
        int wholeX = (int)_scrollX, wholeY = (int)_scrollY;
        if (wholeX == 0 && wholeY == 0) return;
        _scrollX -= wholeX;
        _scrollY -= wholeY;
        _injector.Scroll(wholeX, wholeY);
    }

    // ----- Macros -----

    private async Task RunMacrosAsync()
    {
        try
        {
            await foreach (var steps in _macros.Reader.ReadAllAsync(_shutdown.Token))
            {
                CancellationToken cancel;
                lock (_gate) cancel = _macroCancel.Token;
                var pressed = new List<Key>();
                try
                {
                    foreach (var step in steps) await RunStepAsync(step, pressed, cancel);
                }
                catch (OperationCanceledException) { }
                catch (Exception e)
                {
                    Error?.Invoke($"Macro failed: {e.Message}");
                }
                finally
                {
                    lock (_gate)
                        foreach (var key in pressed) ReleaseKey(key);
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task RunStepAsync(MacroStep step, List<Key> pressed, CancellationToken cancel)
    {
        cancel.ThrowIfCancellationRequested();
        switch (step)
        {
            case WaitStep wait:
                await Task.Delay(wait.Milliseconds, cancel);
                return;
            case OpenStep open:
                _injector.Open(open.Target);
                return;
        }

        lock (_gate)
        {
            cancel.ThrowIfCancellationRequested();
            switch (step)
            {
                case ChordStep chord:
                    foreach (var key in chord.Keys) PressKey(key);
                    for (var i = chord.Keys.Length - 1; i >= 0; i--) ReleaseKey(chord.Keys[i]);
                    break;
                case KeyStep { Down: true } down:
                    PressKey(down.Key);
                    pressed.Add(down.Key);
                    break;
                case KeyStep up:
                    if (pressed.Remove(up.Key)) ReleaseKey(up.Key);
                    break;
                case TextStep text:
                    _injector.TypeText(text.Text);
                    break;
                case ClickStep click:
                    PressButton(click.Button);
                    ReleaseButton(click.Button);
                    break;
            }
        }

        // Give the focused app a moment to keep up between steps.
        await Task.Delay(15, cancel);
    }

    // ----- Lifetime -----

    /// <summary>Releases everything and abandons queued macros. Used when the 3DS goes away.</summary>
    public void ReleaseAll()
    {
        var leftGamepad = false;
        lock (_gate)
        {
            if (_gamepadMode)
            {
                // Unplugging also lets go of everything the game saw as held.
                _gamepadMode = false;
                leftGamepad = true;
                _gamepad!.Disconnect();
            }

            _padTouch = 0;
            _touchStick = default;

            _macroCancel.Cancel();
            _macroCancel = new CancellationTokenSource();
            while (_macros.Reader.TryRead(out _)) { }

            foreach (var key in _keys.Keys.ToArray()) _injector.Key(key, false);
            foreach (var button in _buttons.Keys.ToArray()) _injector.Button(button, false);
            _keys.Clear();
            _buttons.Clear();
            _held.Clear();
            _mask = 0;
            _area = '\0';
            _dragging = _dragCandidate = false;
            _circleX = _circleY = _cstickX = _cstickY = 0;
        }

        if (leftGamepad) GamepadModeChanged?.Invoke(false);
    }

    public async ValueTask DisposeAsync()
    {
        ReleaseAll();
        _shutdown.Cancel();
        await _macroWorker;
    }
}
