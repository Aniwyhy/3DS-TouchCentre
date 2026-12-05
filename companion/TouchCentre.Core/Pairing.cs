using System.Security.Cryptography;
using System.Text;

namespace TouchCentre.Core;

/// <summary>PIN pairing and the list of tokens belonging to paired consoles.</summary>
public sealed class PairingManager
{
    private const int MaxFailures = 5;
    private const int LockoutMs = 30_000;
    private const int MaxTokens = 16;

    private readonly object _gate = new();
    private readonly string? _path;
    private readonly Func<long> _clock;
    private List<string> _tokens = [];
    private int _failures;
    private long _lockedUntil;

    public string Pin { get; private set; } = NewPin();

    public event Action? PinChanged;

    public PairingManager(string? path = null, Func<long>? clock = null)
    {
        _path = path;
        _clock = clock ?? (() => Environment.TickCount64);
        if (path is null) return;
        try
        {
            _tokens = JsonFile.Load<List<string>>(path) ?? [];
        }
        catch (Exception e) when (e is System.Text.Json.JsonException or IOException or UnauthorizedAccessException)
        {
            _tokens = []; // Consoles simply have to pair again.
        }
    }

    private static string NewPin() => RandomNumberGenerator.GetInt32(0, 1_000_000).ToString("D6");

    private static bool Matches(string a, string b) =>
        CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(a), Encoding.UTF8.GetBytes(b));

    public bool IsLockedOut
    {
        get { lock (_gate) return _clock() < _lockedUntil; }
    }

    public bool IsKnownToken(string token)
    {
        lock (_gate) return _tokens.Any(t => Matches(t, token));
    }

    /// <summary>Returns a new token if the PIN is right, otherwise null.</summary>
    public string? TryPair(string pin)
    {
        var changed = false;
        string? token = null;
        lock (_gate)
        {
            if (_clock() < _lockedUntil) return null;
            if (Matches(Pin, pin))
            {
                token = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)).ToLowerInvariant();
                _tokens.Add(token);
                if (_tokens.Count > MaxTokens) _tokens.RemoveAt(0);
                Save();
                _failures = 0;
                Pin = NewPin(); // Each PIN pairs one console.
                changed = true;
            }
            else if (++_failures >= MaxFailures)
            {
                _failures = 0;
                _lockedUntil = _clock() + LockoutMs;
                Pin = NewPin();
                changed = true;
            }
        }

        if (changed) PinChanged?.Invoke();
        return token;
    }

    public void ForgetAll()
    {
        lock (_gate)
        {
            _tokens.Clear();
            Save();
        }
    }

    private void Save()
    {
        if (_path is not null) JsonFile.Save(_path, _tokens);
    }
}
