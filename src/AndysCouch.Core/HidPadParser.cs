namespace AndysCouch.Core;

/// <summary>
/// Turns raw HID input reports from non-Xbox controllers into a <see cref="PadState"/>.
/// PlayStation and Switch Pro controllers are decoded by hand because emulators (through SDL) often
/// switch them into their extended Bluetooth report formats, which Windows' generic HID parsing can't read.
/// Byte layouts follow SDL's HIDAPI drivers.
/// </summary>
public static class HidPadParser
{
    public const ushort SonyVendor = 0x054C;
    public const ushort NintendoVendor = 0x057E;
    public const ushort MicrosoftVendor = 0x045E;

    static readonly HashSet<ushort> DualSenseProducts = new() { 0x0CE6, 0x0DF2 };
    static readonly HashSet<ushort> SwitchProProducts = new() { 0x2009, 0x200E };

    /// <summary>True for controllers this class decodes itself; anything else uses <see cref="FromGeneric"/>.</summary>
    public static bool IsKnown(ushort vendor, ushort product) =>
        vendor == SonyVendor || (vendor == NintendoVendor && SwitchProProducts.Contains(product));

    /// <summary>Decodes one report, or returns null if it isn't an input report we understand (those are ignored).</summary>
    public static PadState? Parse(ushort vendor, ushort product, ReadOnlySpan<byte> report)
    {
        if (report.Length < 2) return null;
        if (vendor == SonyVendor) return Sony(DualSenseProducts.Contains(product), report);
        if (vendor == NintendoVendor) return Switch(report);
        return null;
    }

    static PadState? Sony(bool dualSense, ReadOnlySpan<byte> r)
    {
        // (offset of left stick X, offset of the first buttons byte)
        (int lx, int btn) layout;
        switch (r[0])
        {
            case 0x01 when dualSense && r.Length == 64: layout = (1, 8); break; // DualSense over USB
            case 0x01: layout = (1, 5); break;                                   // DS4 USB, or the short Bluetooth report of either (which Windows pads to 78 bytes)
            case 0x11 when !dualSense: layout = (3, 7); break;                   // DS4 Bluetooth, full report
            case 0x31 when dualSense: layout = (2, 9); break;                    // DualSense Bluetooth, full report
            default: return null;
        }
        if (r.Length < layout.btn + 3) return null;

        byte b0 = r[layout.btn], b1 = r[layout.btn + 1], b2 = r[layout.btn + 2];
        var (hu, hr, hd, hl) = Hat(b0 & 0x0F);
        byte x = r[layout.lx], y = r[layout.lx + 1];
        return new PadState(
            Up: hu || y < 64, Down: hd || y > 192, Left: hl || x < 64, Right: hr || x > 192,
            A: (b0 & 0x20) != 0,      // Cross
            B: (b0 & 0x40) != 0,      // Circle
            Start: (b1 & 0x20) != 0,  // Options
            View: (b1 & 0x10) != 0,   // Share / Create
            Guide: (b2 & 0x01) != 0,  // PS button
            L1: (b1 & 0x01) != 0, R1: (b1 & 0x02) != 0);
    }

    static PadState? Switch(ReadOnlySpan<byte> r)
    {
        switch (r[0])
        {
            case 0x30 when r.Length >= 9: // full report (what SDL and most emulators switch the controller to)
            {
                byte right = r[3], shared = r[4], left = r[5];
                int sx = r[6] | ((r[7] & 0x0F) << 8);
                int sy = (r[7] >> 4) | (r[8] << 4);
                return new PadState(
                    Up: (left & 0x02) != 0 || sy > 2048 + 800,
                    Down: (left & 0x01) != 0 || (sy > 0 && sy < 2048 - 800),
                    Left: (left & 0x08) != 0 || (sx > 0 && sx < 2048 - 800),
                    Right: (left & 0x04) != 0 || sx > 2048 + 800,
                    A: (right & 0x08) != 0,     // A (right button, Nintendo's confirm)
                    B: (right & 0x04) != 0,     // B
                    Start: (shared & 0x02) != 0, // +
                    View: (shared & 0x01) != 0,  // -
                    Guide: (shared & 0x10) != 0, // Home
                    L1: (left & 0x40) != 0, R1: (right & 0x40) != 0);
            }
            case 0x3F when r.Length >= 4: // simple Bluetooth report (the controller's default)
            {
                byte b0 = r[1], b1 = r[2];
                var (hu, hr, hd, hl) = Hat(r[3]);
                return new PadState(hu, hd, hl, hr,
                    A: (b0 & 0x02) != 0, B: (b0 & 0x01) != 0,
                    Start: (b1 & 0x02) != 0, View: (b1 & 0x01) != 0, Guide: (b1 & 0x10) != 0,
                    L1: (b0 & 0x10) != 0, R1: (b0 & 0x20) != 0);
            }
            default:
                return null;
        }
    }

    /// <summary>
    /// Maps a generic HID gamepad (8BitDo in D-input mode, Logitech, etc.). Buttons are HID button numbers (1-based);
    /// the usual DirectInput order is assumed: 2 = bottom face button, 3 = right face button, 5 and 6 = shoulder buttons, 9 = select, 10 = start, 13 = home.
    /// Hat is 0-7 clockwise from up, or null when released. Stick values are -1..1 (null if the device has none).
    /// </summary>
    public static PadState FromGeneric(IReadOnlyCollection<int> buttons, int? hat, double? x, double? y)
    {
        var (hu, hr, hd, hl) = hat is >= 0 and <= 7 ? Hat(hat.Value) : (false, false, false, false);
        return new PadState(
            Up: hu || y < -0.5, Down: hd || y > 0.5, Left: hl || x < -0.5, Right: hr || x > 0.5,
            A: buttons.Contains(2), B: buttons.Contains(3),
            Start: buttons.Contains(10), View: buttons.Contains(9), Guide: buttons.Contains(13),
            L1: buttons.Contains(5), R1: buttons.Contains(6));
    }

    /// <summary>Hat switch: 0 = up, clockwise to 7 = up-left; anything else = released.</summary>
    static (bool up, bool right, bool down, bool left) Hat(int h) => h switch
    {
        0 => (true, false, false, false),
        1 => (true, true, false, false),
        2 => (false, true, false, false),
        3 => (false, true, true, false),
        4 => (false, false, true, false),
        5 => (false, false, true, true),
        6 => (false, false, false, true),
        7 => (true, false, false, true),
        _ => (false, false, false, false),
    };
}
