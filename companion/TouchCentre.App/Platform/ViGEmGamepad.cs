using Nefarius.ViGEm.Client;
using Nefarius.ViGEm.Client.Targets;
using Nefarius.ViGEm.Client.Targets.Xbox360;
using TouchCentre.Core;

namespace TouchCentre.App.Platform;

/// <summary>A virtual Xbox 360 controller, provided by the ViGEmBus driver.</summary>
internal sealed class ViGEmGamepad : IGamepad
{
    public const string DriverUrl = "https://github.com/nefarius/ViGEmBus/releases";
    private const string Missing = "Install the ViGEmBus driver on the PC";

    private ViGEmClient? _client;
    private IXbox360Controller? _controller;

    public static bool IsDriverAvailable()
    {
        try
        {
            using var client = new ViGEmClient();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    public void Connect()
    {
        try
        {
            _client = new ViGEmClient();
            _controller = _client.CreateXbox360Controller();
            _controller.AutoSubmitReport = false;
            _controller.Connect();
        }
        catch (Exception e)
        {
            // The library throws its own exception types; all mean the driver cannot be used.
            Disconnect();
            throw new InvalidOperationException(IsDriverAvailable() ? $"Controller failed: {e.GetType().Name}" : Missing);
        }
    }

    public void Submit(GamepadState state)
    {
        if (_controller is null) return;
        _controller.SetButtonsFull((ushort)state.Buttons);
        _controller.SetSliderValue(Xbox360Slider.LeftTrigger, state.LeftTrigger);
        _controller.SetSliderValue(Xbox360Slider.RightTrigger, state.RightTrigger);
        _controller.SetAxisValue(Xbox360Axis.LeftThumbX, state.LeftX);
        _controller.SetAxisValue(Xbox360Axis.LeftThumbY, state.LeftY);
        _controller.SetAxisValue(Xbox360Axis.RightThumbX, state.RightX);
        _controller.SetAxisValue(Xbox360Axis.RightThumbY, state.RightY);
        _controller.SubmitReport();
    }

    public void Disconnect()
    {
        try
        {
            _controller?.Disconnect();
        }
        catch (Exception)
        {
            // Never plugged in, or the driver went away.
        }

        _controller = null;
        _client?.Dispose();
        _client = null;
    }
}
