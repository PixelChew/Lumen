using Lumen.Core;

namespace Lumen.Presentation.Lights;

internal static class LightChanges
{
    /// <summary>Used until a bulb has been read for the first time.</summary>
    private static readonly LightState Unread = new(false, 100, LightMode.White, 255, 255, 255, 50);

    /// <summary>How a bulb should look once the change has gone through.</summary>
    public static LightState Apply(LightState? before, LightChange change)
    {
        var state = before ?? Unread;
        if (change.IsOn is { } on) state = state with { IsOn = on };
        if (change.Brightness is { } brightness) state = state with { Brightness = brightness };
        if (change.Colour is { } c) state = state with { Mode = LightMode.Colour, R = c.R, G = c.G, B = c.B };
        if (change.Warmth is { } warmth) state = state with { Mode = LightMode.White, Warmth = warmth };
        return state;
    }

    /// <summary>Joins two changes that have not been sent yet. The newer one wins.</summary>
    public static LightChange Join(LightChange? older, LightChange newer)
    {
        if (older is null) return newer;
        var joined = older with
        {
            IsOn = newer.IsOn ?? older.IsOn,
            Brightness = newer.Brightness ?? older.Brightness,
        };
        // A bulb shows a colour or a white, never both.
        if (newer.Colour is not null) return joined with { Colour = newer.Colour, Warmth = null };
        if (newer.Warmth is not null) return joined with { Colour = null, Warmth = newer.Warmth };
        return joined;
    }

    /// <summary>
    /// The change that gives a bulb a saved look. Brightness goes to the nearest step of 10. A bulb to be turned off
    /// is only told that, so sending a colour never wakes it.
    /// </summary>
    public static LightChange Set(LightState look) => !look.IsOn
        ? new LightChange { IsOn = false }
        : Restore(look) with { Brightness = Step(look.Brightness) };

    public static int Step(int brightness) => Math.Clamp((brightness + 5) / 10 * 10, 10, 100);

    public static LightChange Restore(LightState state) => new()
    {
        IsOn = state.IsOn,
        Brightness = state.Brightness,
        Colour = state.Mode == LightMode.Colour ? (state.R, state.G, state.B) : null,
        Warmth = state.Mode == LightMode.White ? state.Warmth : null,
    };
}
