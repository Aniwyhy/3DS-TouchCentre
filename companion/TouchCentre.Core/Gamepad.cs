namespace TouchCentre.Core;

/// <summary>Bit values match XInput.</summary>
[Flags]
public enum PadButtons : ushort
{
    None = 0,
    Up = 0x0001,
    Down = 0x0002,
    Left = 0x0004,
    Right = 0x0008,
    Start = 0x0010,
    Back = 0x0020,
    LS = 0x0040,
    RS = 0x0080,
    LB = 0x0100,
    RB = 0x0200,
    Guide = 0x0400,
    A = 0x1000,
    B = 0x2000,
    X = 0x4000,
    Y = 0x8000,
}

/// <summary>What a console button does in controller mode.</summary>
public enum PadControl
{
    None, A, B, X, Y, LB, RB, LT, RT, LS, RS, Back, Start, Guide, Up, Down, Left, Right,
}

public readonly record struct GamepadState(
    PadButtons Buttons, byte LeftTrigger, byte RightTrigger, short LeftX, short LeftY, short RightX, short RightY);

/// <summary>A virtual game controller.</summary>
public interface IGamepad
{
    /// <summary>Plugs the controller in. Throws InvalidOperationException with a readable reason.</summary>
    void Connect();

    void Submit(GamepadState state);

    void Disconnect();
}

public static class GamepadMapping
{
    /// <summary>Touch buttons of the controller screen, in id order from InputController.FirstPadButton.</summary>
    public static readonly PadControl[] TouchButtons =
        [PadControl.LT, PadControl.RT, PadControl.LB, PadControl.RB, PadControl.LS, PadControl.RS, PadControl.Guide];

    /// <summary>
    /// Nintendo and Xbox pads swap A/B and X/Y. By default buttons keep their position;
    /// with matchLetters they keep their name instead.
    /// </summary>
    public static Dictionary<PhysicalButton, PadControl> Create(bool matchLetters = false, bool shouldersAsTriggers = false) => new()
    {
        [PhysicalButton.A] = matchLetters ? PadControl.A : PadControl.B,
        [PhysicalButton.B] = matchLetters ? PadControl.B : PadControl.A,
        [PhysicalButton.X] = matchLetters ? PadControl.X : PadControl.Y,
        [PhysicalButton.Y] = matchLetters ? PadControl.Y : PadControl.X,
        [PhysicalButton.L] = shouldersAsTriggers ? PadControl.LT : PadControl.LB,
        [PhysicalButton.R] = shouldersAsTriggers ? PadControl.RT : PadControl.RB,
        [PhysicalButton.ZL] = shouldersAsTriggers ? PadControl.LB : PadControl.LT,
        [PhysicalButton.ZR] = shouldersAsTriggers ? PadControl.RB : PadControl.RT,
        [PhysicalButton.Up] = PadControl.Up,
        [PhysicalButton.Down] = PadControl.Down,
        [PhysicalButton.Left] = PadControl.Left,
        [PhysicalButton.Right] = PadControl.Right,
        [PhysicalButton.Start] = PadControl.Start,
        [PhysicalButton.Select] = PadControl.Back,
    };

    public static GamepadState Compose(IEnumerable<PadControl> held, (short X, short Y) left, (short X, short Y) right)
    {
        var buttons = PadButtons.None;
        byte leftTrigger = 0, rightTrigger = 0;
        foreach (var control in held)
        {
            if (control == PadControl.LT) leftTrigger = byte.MaxValue;
            else if (control == PadControl.RT) rightTrigger = byte.MaxValue;
            else if (control != PadControl.None) buttons |= Enum.Parse<PadButtons>(control.ToString());
        }

        return new GamepadState(buttons, leftTrigger, rightTrigger, left.X, left.Y, right.X, right.Y);
    }

    /// <summary>Scales a stick to the XInput range, keeping its direction.</summary>
    public static (short X, short Y) Axis(double x, double y, double max)
    {
        var length = Math.Sqrt(x * x + y * y) / max;
        var scale = length > 1 ? 1 / length : 1;
        return ((short)Math.Round(Math.Clamp(x / max * scale, -1, 1) * short.MaxValue),
                (short)Math.Round(Math.Clamp(y / max * scale, -1, 1) * short.MaxValue));
    }
}
