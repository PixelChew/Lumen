namespace Lumen.Core.Theming;

/// <summary>An RGBA colour used across Lumen themes.</summary>
public readonly record struct ThemeRgba(byte A, byte R, byte G, byte B)
{
    public string ToHex() => $"#{A:X2}{R:X2}{G:X2}{B:X2}";

    public static ThemeRgba FromRgb(byte r, byte g, byte b) => new(255, r, g, b);

    public static bool TryParse(string? text, out ThemeRgba colour) =>
        ThemeColorParser.TryParse(text, out colour);

    public override string ToString() => ToHex();
}

/// <summary>Parses #RGB, #ARGB, #RRGGBB and #AARRGGBB hex colour strings without throwing.</summary>
public static class ThemeColorParser
{
    public static bool TryParse(string? text, out ThemeRgba colour)
    {
        colour = default;
        if (string.IsNullOrWhiteSpace(text))
            return false;

        var span = text.AsSpan().Trim();
        if (span.Length < 4 || span[0] != '#')
            return false;

        var hex = span[1..];
        switch (hex.Length)
        {
            case 3:
            {
                if (!TryHexNibble(hex[0], out var r) ||
                    !TryHexNibble(hex[1], out var g) ||
                    !TryHexNibble(hex[2], out var b))
                    return false;

                colour = new ThemeRgba(255, (byte)(r * 17), (byte)(g * 17), (byte)(b * 17));
                return true;
            }
            case 4:
            {
                if (!TryHexNibble(hex[0], out var a) ||
                    !TryHexNibble(hex[1], out var r) ||
                    !TryHexNibble(hex[2], out var g) ||
                    !TryHexNibble(hex[3], out var b))
                    return false;

                colour = new ThemeRgba((byte)(a * 17), (byte)(r * 17), (byte)(g * 17), (byte)(b * 17));
                return true;
            }
            case 6:
            {
                if (!TryHexByte(hex[0], hex[1], out var r) ||
                    !TryHexByte(hex[2], hex[3], out var g) ||
                    !TryHexByte(hex[4], hex[5], out var b))
                    return false;

                colour = new ThemeRgba(255, r, g, b);
                return true;
            }
            case 8:
            {
                if (!TryHexByte(hex[0], hex[1], out var a) ||
                    !TryHexByte(hex[2], hex[3], out var r) ||
                    !TryHexByte(hex[4], hex[5], out var g) ||
                    !TryHexByte(hex[6], hex[7], out var b))
                    return false;

                colour = new ThemeRgba(a, r, g, b);
                return true;
            }
            default:
                return false;
        }
    }

    private static bool TryHexByte(char high, char low, out byte value)
    {
        if (TryHexNibble(high, out var h) && TryHexNibble(low, out var l))
        {
            value = (byte)((h << 4) | l);
            return true;
        }

        value = 0;
        return false;
    }

    private static bool TryHexNibble(char c, out int value)
    {
        if (c is >= '0' and <= '9')
        {
            value = c - '0';
            return true;
        }

        if (c is >= 'a' and <= 'f')
        {
            value = c - 'a' + 10;
            return true;
        }

        if (c is >= 'A' and <= 'F')
        {
            value = c - 'A' + 10;
            return true;
        }

        value = 0;
        return false;
    }
}
