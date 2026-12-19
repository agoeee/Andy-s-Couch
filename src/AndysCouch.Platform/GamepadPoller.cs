using System.Diagnostics;
using System.Runtime.Versioning;
using AndysCouch.Core;

namespace AndysCouch.Platform;

/// <summary>
/// Reads Xbox-style (XInput) controllers about 60 times a second, even while another app has focus,
/// merges in any other controllers passed to the constructor, and reports couch actions. Actions are raised on a background thread.
/// </summary>
[SupportedOSPlatform("windows")]
public sealed class GamepadPoller : IDisposable
{
    const ushort DPAD_UP = 0x0001, DPAD_DOWN = 0x0002, DPAD_LEFT = 0x0004, DPAD_RIGHT = 0x0008;
    const ushort START = 0x0010, BACK = 0x0020, LB = 0x0100, RB = 0x0200, A = 0x1000, B = 0x2000;
    const short StickThreshold = 16000;

    readonly InputRepeater _repeater = new();
    readonly Thread _thread;
    readonly Stopwatch _clock = Stopwatch.StartNew();
    readonly TimeSpan[] _nextCheckDisconnected = new TimeSpan[4];
    volatile bool _running = true;

    public event Action<PadAction>? Action;

    /// <summary>False if XInput isn't available (very old Windows); other controllers, keyboard and mouse still work.</summary>
    public bool Available { get; private set; } = true;

    readonly Func<PadState>? _extra;
    readonly Func<bool>? _extraConnected;
    bool _xinputConnected;

    /// <param name="extra">Other controllers to merge in, e.g. PlayStation and Switch pads read through Raw Input.</param>
    /// <param name="extraConnected">Whether any of those are plugged in. Without any controller the loop slows down.</param>
    public GamepadPoller(Func<PadState>? extra = null, Func<bool>? extraConnected = null)
    {
        _extra = extra;
        _extraConnected = extraConnected;
        _thread = new Thread(Loop) { IsBackground = true, Name = "AndysCouch gamepad" };
        _thread.Start();
    }

    void Loop()
    {
        while (_running)
        {
            var now = _clock.Elapsed;
            var combined = new PadState();
            if (Available)
            {
                try
                {
                    combined = ReadAll(now);
                }
                catch (DllNotFoundException)
                {
                    Available = false; // no XInput: other controllers still work
                }
            }

            if (_extra is not null)
            {
                try { combined = combined.Or(_extra()); }
                catch (Exception) { /* keep going with XInput only */ }
            }

            foreach (var a in _repeater.Update(combined, now))
                Action?.Invoke(a);

            bool connected = _xinputConnected || (_extra is not null && _extraConnected?.Invoke() != false);
            Thread.Sleep(connected ? 16 : 200);
        }
    }

    PadState ReadAll(TimeSpan now)
    {
        _xinputConnected = false;
        bool up = false, down = false, left = false, right = false, a = false, b = false, start = false, view = false, l1 = false, r1 = false;
        for (uint i = 0; i < 4; i++)
        {
            // Asking about an unplugged controller is slow, so empty slots are only checked every 2 seconds.
            if (now < _nextCheckDisconnected[i]) continue;
            if (Native.XInputGetState(i, out var st) != Native.ERROR_SUCCESS)
            {
                _nextCheckDisconnected[i] = now + TimeSpan.FromSeconds(2);
                continue;
            }
            _xinputConnected = true;
            var g = st.Gamepad;
            var btn = g.wButtons;
            up |= (btn & DPAD_UP) != 0 || g.sThumbLY > StickThreshold;
            down |= (btn & DPAD_DOWN) != 0 || g.sThumbLY < -StickThreshold;
            left |= (btn & DPAD_LEFT) != 0 || g.sThumbLX < -StickThreshold;
            right |= (btn & DPAD_RIGHT) != 0 || g.sThumbLX > StickThreshold;
            a |= (btn & A) != 0;
            b |= (btn & B) != 0;
            start |= (btn & START) != 0;
            view |= (btn & BACK) != 0;
            l1 |= (btn & LB) != 0;
            r1 |= (btn & RB) != 0;
        }
        return new PadState(up, down, left, right, a, b, start, view, L1: l1, R1: r1);
    }

    public void Dispose()
    {
        _running = false;
    }
}
