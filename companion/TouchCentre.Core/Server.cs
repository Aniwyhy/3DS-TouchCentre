using System.Globalization;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;

namespace TouchCentre.Core;

/// <summary>Discovery responder and session server. See docs/protocol.md.</summary>
public sealed class TouchServer : IAsyncDisposable
{
    private const int MaxLine = 256;
    private const int MaxConnections = 4;
    private const int MaxPinAttempts = 3;
    private static readonly TimeSpan HandshakeTimeout = TimeSpan.FromSeconds(60);
    private static readonly TimeSpan IdleTimeout = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan WriteTimeout = TimeSpan.FromSeconds(3);

    private readonly InputController _controller;
    private readonly PairingManager _pairing;
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Task> _tasks = [];
    private readonly object _gate = new();

    private AppConfig _config;
    private TcpListener? _listener;
    private UdpClient? _discovery;
    private Session? _active;
    private int _connections;

    /// <summary>Name of the connected console, or null when none is connected.</summary>
    public event Action<string?>? ClientChanged;

    public event Action<string>? Error;

    /// <summary>Connection diagnostics. Never contains tokens, PINs or input.</summary>
    public event Action<string>? Log;

    public int Port { get; private set; }

    public TouchServer(InputController controller, PairingManager pairing, AppConfig config)
    {
        _controller = controller;
        _pairing = pairing;
        _config = config.Clone().Normalize();
        _controller.Error += message => Error?.Invoke(message);
    }

    /// <summary>Port 0 picks a free port, which the tests use.</summary>
    public void Start(int port, bool enableDiscovery = true)
    {
        _listener = new TcpListener(IPAddress.Any, port);
        _listener.Start();
        Port = ((IPEndPoint)_listener.LocalEndpoint).Port;
        _tasks.Add(AcceptAsync(_listener));
        _tasks.Add(TickAsync());

        if (!enableDiscovery) return;
        try
        {
            // Consoles always search on the default port; the reply carries the real one.
            _discovery = new UdpClient(new IPEndPoint(IPAddress.Any, AppConfig.DefaultPort));
            _tasks.Add(DiscoverAsync(_discovery));
        }
        catch (SocketException e)
        {
            Error?.Invoke($"Automatic discovery is unavailable ({e.Message}). Enter the IP address on the 3DS instead.");
        }
    }

    public void UpdateConfig(AppConfig config)
    {
        var copy = config.Clone().Normalize();
        _controller.UpdateConfig(copy);
        Session? active;
        lock (_gate)
        {
            _config = copy;
            active = _active;
        }

        if (active is not null) _ = SendLayoutAsync(active);
    }

    public void DisconnectClient()
    {
        lock (_gate) _active?.Close();
    }

    public static IEnumerable<string> LocalAddresses() =>
        NetworkInterface.GetAllNetworkInterfaces()
            .Where(n => n.OperationalStatus == OperationalStatus.Up && n.NetworkInterfaceType != NetworkInterfaceType.Loopback)
            // Adapters with a gateway first: virtual machine adapters usually have none.
            .OrderByDescending(n => n.GetIPProperties().GatewayAddresses.Count > 0)
            .SelectMany(n => n.GetIPProperties().UnicastAddresses)
            .Select(a => a.Address)
            .Where(a => a.AddressFamily == AddressFamily.InterNetwork && IsLocal(a) && !a.ToString().StartsWith("169.254."))
            .Select(a => a.ToString())
            .Distinct();

    /// <summary>Loopback, private and link-local IPv4 only.</summary>
    public static bool IsLocal(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address)) return true;
        if (address.AddressFamily != AddressFamily.InterNetwork) return false;
        var b = address.GetAddressBytes();
        return b[0] == 10
            || (b[0] == 172 && b[1] is >= 16 and <= 31)
            || (b[0] == 192 && b[1] == 168)
            || (b[0] == 169 && b[1] == 254);
    }

    private async Task DiscoverAsync(UdpClient udp)
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                var request = await udp.ReceiveAsync(_stop.Token);
                Log?.Invoke($"discovery packet from {request.RemoteEndPoint}, {request.Buffer.Length} bytes");
                if (!IsLocal(request.RemoteEndPoint.Address) || Encoding.ASCII.GetString(request.Buffer) != "3DSTC?1") continue;
                var reply = Encoding.UTF8.GetBytes($"3DSTC!1 {Port} {Environment.MachineName}");
                await udp.SendAsync(reply, request.RemoteEndPoint, _stop.Token);
            }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            catch (SocketException)
            {
                await Task.Delay(200);
            }
        }
    }

    private async Task AcceptAsync(TcpListener listener)
    {
        while (!_stop.IsCancellationRequested)
        {
            try
            {
                var client = await listener.AcceptTcpClientAsync(_stop.Token);
                var remote = (client.Client.RemoteEndPoint as IPEndPoint)?.Address;
                Log?.Invoke($"TCP connection from {remote}");
                if (remote is null || !IsLocal(remote) || Interlocked.Increment(ref _connections) > MaxConnections)
                {
                    if (remote is not null && IsLocal(remote)) Interlocked.Decrement(ref _connections);
                    client.Dispose();
                    continue;
                }

                _ = ServeAsync(client);
            }
            catch (OperationCanceledException) { return; }
            catch (ObjectDisposedException) { return; }
            catch (SocketException e)
            {
                Error?.Invoke(e.Message);
                await Task.Delay(200);
            }
        }
    }

    private async Task TickAsync()
    {
        using var timer = new PeriodicTimer(TimeSpan.FromMilliseconds(10));
        try
        {
            while (await timer.WaitForNextTickAsync(_stop.Token))
            {
                try
                {
                    lock (_gate)
                        if (_active is not null) _controller.Tick();
                }
                catch (Exception e)
                {
                    Error?.Invoke($"Input failed: {e.Message}");
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task ServeAsync(TcpClient client)
    {
        var session = new Session(client, _stop.Token);
        try
        {
            client.NoDelay = true;
            var name = await HandshakeAsync(session);
            Log?.Invoke(name is null ? "handshake did not complete" : $"authenticated: {name}");
            if (name is null) return;

            lock (_gate)
            {
                _active?.Close();
                _controller.ReleaseAll();
                _active = session;
            }

            await session.SendAsync($"OK {Clean(Environment.MachineName, 40)}\n", WriteTimeout);
            await SendLayoutAsync(session);
            ClientChanged?.Invoke(name);

            while (await session.ReadLineAsync(IdleTimeout) is { } line)
            {
                if (line == "PING")
                {
                    await session.SendAsync("PONG\n", WriteTimeout);
                    continue;
                }

                string? reply = null;
                lock (_gate)
                {
                    if (_active != session) break;
                    try
                    {
                        reply = Dispatch(line);
                    }
                    catch (Exception e)
                    {
                        Error?.Invoke($"Input failed: {e.Message}");
                    }
                }

                if (reply is not null) await session.SendAsync(reply, WriteTimeout);
            }
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException or InvalidDataException)
        {
            // A console that sleeps or leaves Wi-Fi range ends up here; that is normal.
            Log?.Invoke($"connection ended: {e.GetType().Name}: {e.Message}");
        }
        finally
        {
            var wasActive = false;
            lock (_gate)
            {
                if (_active == session)
                {
                    _active = null;
                    wasActive = true;
                    _controller.ReleaseAll();
                }
            }

            if (wasActive) ClientChanged?.Invoke(null);
            Log?.Invoke("connection closed");
            session.Dispose();
            Interlocked.Decrement(ref _connections);
        }
    }

    /// <summary>Returns the console's name once authenticated, or null if refused.</summary>
    private async Task<string?> HandshakeAsync(Session session)
    {
        var hello = (await session.ReadLineAsync(IdleTimeout))?.Split(' ', 4);
        Log?.Invoke(hello is null ? "closed before HELLO" : $"first message: {hello[0]}, {hello.Length} fields");
        if (hello is not ["HELLO", "1", var token, var name])
        {
            await session.SendAsync("DENY unsupported version\n", WriteTimeout);
            return null;
        }

        name = Clean(name, 40);
        if (_pairing.IsKnownToken(token)) return name;

        for (var attempt = 0; attempt < MaxPinAttempts; attempt++)
        {
            if (_pairing.IsLockedOut) break;
            await session.SendAsync("NEEDPIN\n", WriteTimeout);
            Log?.Invoke("asked for the PIN");
            var answer = await session.ReadLineAsync(HandshakeTimeout);
            if (answer is null || !answer.StartsWith("PIN ", StringComparison.Ordinal)) return null;
            if (_pairing.TryPair(answer[4..].Trim()) is { } issued)
            {
                await session.SendAsync($"TOKEN {issued}\n", WriteTimeout);
                return name;
            }
        }

        await session.SendAsync(
            _pairing.IsLockedOut ? "DENY too many wrong PINs, wait 30 seconds\n" : "DENY wrong PIN\n", WriteTimeout);
        return null;
    }

    /// <summary>Applies one input message and returns the reply to send, if any.</summary>
    private string? Dispatch(string line)
    {
        var p = line.Split(' ');
        switch (p)
        {
            case ["M", "game" or "pad"]:
                var problem = _controller.SetGamepadMode(p[1] == "game");
                Log?.Invoke(problem is null ? $"mode: {p[1]}" : $"mode {p[1]} failed: {problem}");
                return $"MODE {p[1]} {(problem is null ? "ok" : Clean(problem, 80))}\n";
            case ["R", var rx, var ry] when Int(rx, out var px) && Int(ry, out var py):
                _controller.TouchStick(Math.Clamp(px, -100, 100), Math.Clamp(py, -100, 100));
                break;
            case ["T", "P" or "S", var x, var y] when Int(x, out var tx) && Int(y, out var ty):
                _controller.Touch(p[1][0], Math.Clamp(tx, 0, 319), Math.Clamp(ty, 0, 239));
                break;
            case ["U"]:
                _controller.TouchEnd();
                break;
            case ["K", var mask] when uint.TryParse(mask, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var bits):
                _controller.SetButtonMask(bits);
                break;
            case ["V", var id, "0" or "1"] when Int(id, out var button):
                _controller.VirtualButton(button, p[2] == "1");
                break;
            case ["A", var a, var b, var c, var d] when Int(a, out var cx) && Int(b, out var cy) && Int(c, out var sx) && Int(d, out var sy):
                _controller.Sticks(Stick(cx), Stick(cy), Stick(sx), Stick(sy));
                break;
        }

        return null;

        static bool Int(string s, out int value) =>
            int.TryParse(s, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out value);
        static int Stick(int v) => Math.Clamp(v, -160, 160);
    }

    public static string BuildLayout(AppConfig config)
    {
        var text = new StringBuilder("CFG\n");
        for (var i = 0; i < config.Deck.Count; i++)
        {
            var slot = config.Deck[i];
            var color = slot.Color.TrimStart('#');
            if (color.Length != 6 || !color.All(Uri.IsHexDigit)) color = "303846";
            text.Append("BTN ").Append(i).Append(' ').Append(color).Append(' ').Append(Clean(slot.Label, 20)).Append('\n');
        }

        return text.Append("END\n").ToString();
    }

    /// <summary>Strips line breaks and keeps whole characters, so a label cannot forge protocol lines.</summary>
    private static string Clean(string text, int maxRunes)
    {
        var result = new StringBuilder();
        foreach (var rune in text.EnumerateRunes().Where(r => !Rune.IsControl(r)).Take(maxRunes))
            result.Append(rune.ToString());
        return result.ToString().Trim();
    }

    private async Task SendLayoutAsync(Session session)
    {
        string layout;
        lock (_gate) layout = BuildLayout(_config);
        try
        {
            await session.SendAsync(layout, WriteTimeout);
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            session.Close();
        }
    }

    public async ValueTask DisposeAsync()
    {
        _stop.Cancel();
        _listener?.Stop();
        _discovery?.Dispose();
        lock (_gate)
        {
            _active?.Close();
            _controller.ReleaseAll();
        }

        await Task.WhenAll(_tasks);
    }

    private sealed class Session : IDisposable
    {
        private readonly TcpClient _client;
        private readonly NetworkStream _stream;
        private readonly CancellationTokenSource _closed;
        private readonly CancellationToken _token;
        private readonly SemaphoreSlim _writing = new(1, 1);
        private readonly byte[] _buffer = new byte[1024];
        private int _length;

        public Session(TcpClient client, CancellationToken stop)
        {
            _client = client;
            _stream = client.GetStream();
            _closed = CancellationTokenSource.CreateLinkedTokenSource(stop);
            _token = _closed.Token;
        }

        public async Task<string?> ReadLineAsync(TimeSpan timeout)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(_token);
            limit.CancelAfter(timeout);
            while (true)
            {
                var end = Array.IndexOf(_buffer, (byte)'\n', 0, _length);
                if (end > MaxLine || (end < 0 && _length > MaxLine)) throw new InvalidDataException("Line too long");
                if (end >= 0)
                {
                    var line = Encoding.UTF8.GetString(_buffer, 0, end).TrimEnd('\r');
                    _length -= end + 1;
                    Array.Copy(_buffer, end + 1, _buffer, 0, _length);
                    return line;
                }

                var read = await _stream.ReadAsync(_buffer.AsMemory(_length), limit.Token);
                if (read == 0) return null;
                _length += read;
            }
        }

        public async Task SendAsync(string text, TimeSpan timeout)
        {
            using var limit = CancellationTokenSource.CreateLinkedTokenSource(_token);
            limit.CancelAfter(timeout);
            await _writing.WaitAsync(limit.Token);
            try
            {
                await _stream.WriteAsync(Encoding.UTF8.GetBytes(text), limit.Token);
            }
            finally
            {
                _writing.Release();
            }
        }

        public void Close()
        {
            try { _closed.Cancel(); }
            catch (ObjectDisposedException) { }
        }

        public void Dispose()
        {
            _client.Dispose();
            _closed.Dispose();
        }
    }
}
