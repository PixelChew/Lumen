using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using Lumen.Core;

namespace Lumen.Meross;

/// <summary>What is known about one bulb right now.</summary>
internal sealed class BulbRecord(Bulb info, BrokerAddress address, bool reachable)
{
    private readonly Lock _gate = new();
    private Bulb _info = info;
    private BulbStatus _status = new(info.Id, reachable, null);
    private int _version;
    private int _identifying;

    public string Id { get; } = info.Id;
    public BrokerAddress Address { get; } = address;

    public Bulb Info
    {
        get => Volatile.Read(ref _info);
        set => Volatile.Write(ref _info, value);
    }

    public BulbStatus Status
    {
        get { lock (_gate) return _status; }
    }

    /// <summary>Goes up each time the bulb is heard from, so a slow read or a late timeout can tell it is out of date.</summary>
    public int Version
    {
        get { lock (_gate) return _version; }
    }

    public bool IsIdentifying => Volatile.Read(ref _identifying) == 1;
    public bool TryStartIdentify() => Interlocked.Exchange(ref _identifying, 1) == 0;
    public void EndIdentify() => Volatile.Write(ref _identifying, 0);

    /// <summary>Stores what is new. Returns true if anything really changed.</summary>
    public bool Update(bool reachable, Func<LightState?, LightState?>? change = null)
    {
        lock (_gate)
        {
            var state = change is null ? _status.State : change(_status.State);
            if (reachable) _version++;
            var next = new BulbStatus(Id, reachable, state);
            if (next == _status) return false;
            _status = next;
            return true;
        }
    }
}

/// <summary>Turns Meross's description of a light into Lumen's, and back.</summary>
internal static class LightTranslator
{
    // The bulb's "capacity" says which settings are in use. The numbers add up, so a colour is 5 and a white is 6.
    // Without the 4 a bulb ignores the brightness it is sent.
    private const int Colour = 1, White = 2, Brightness = 4;

    /// <summary>Reads a bulb's full record. Null if it does not say everything needed.</summary>
    public static LightState? ReadAll(JsonElement payload)
    {
        if (!TryGet(payload, "all", out var all) || !TryGet(all, "digest", out var digest)
            || !TryGet(digest, "light", out var lightJson)
            || First(lightJson, MerossJson.Default.LightWire) is not { } light) return null;

        var toggle = TryGet(digest, "togglex", out var toggleJson) ? First(toggleJson, MerossJson.Default.ToggleWire) : null;
        if ((toggle?.Onoff ?? light.Onoff) is not { } onoff || Mode(light.Capacity) is null) return null;
        return Merge(new LightState(onoff == 1, 100, LightMode.White, 255, 255, 255, 50), light);
    }

    /// <summary>Adds a pushed update to what is known. Null if the update leaves the mode unclear.</summary>
    public static LightState? Merge(LightState state, LightWire light)
    {
        var mode = Mode(light.Capacity) ?? (light.Rgb, light.Temperature) switch
        {
            (null, null) => state.Mode,
            (not null, null) => LightMode.Colour,
            (null, not null) => LightMode.White,
            _ => (LightMode?)null,
        };
        if (mode is null) return null;

        if (light.Rgb is { } rgb)
        {
            state = state with { R = (byte)(rgb >> 16 & 255), G = (byte)(rgb >> 8 & 255), B = (byte)(rgb & 255) };
        }
        return state with
        {
            Mode = mode.Value,
            Brightness = Math.Clamp(light.Luminance ?? state.Brightness, 1, 100),
            Warmth = Math.Clamp(light.Temperature ?? state.Warmth, 0, 100),
        };
    }

    /// <summary>Applies the look part of a change: colour, warmth and brightness, but not on or off.</summary>
    public static LightState Merge(LightState state, LightChange change)
    {
        if (change.Colour is { } c) state = state with { Mode = LightMode.Colour, R = c.R, G = c.G, B = c.B };
        if (change.Warmth is { } warmth) state = state with { Mode = LightMode.White, Warmth = Math.Clamp(warmth, 0, 100) };
        if (change.Brightness is { } brightness) state = state with { Brightness = Math.Clamp(brightness, 1, 100) };
        return state;
    }

    /// <summary>
    /// Always sends the whole look: colour with brightness, or white with brightness.
    /// Those are the two forms proven on the real bulbs.
    /// </summary>
    public static JsonElement LightCommand(LightState state)
    {
        var colour = state.Mode == LightMode.Colour;
        return JsonSerializer.SerializeToElement(new LightPayload
        {
            Light = new LightWire
            {
                Channel = 0,
                Gradual = 0,
                Capacity = (colour ? Colour : White) | Brightness,
                Luminance = state.Brightness,
                Rgb = colour ? (state.R << 16) | (state.G << 8) | state.B : null,
                Temperature = colour ? null : Math.Max(state.Warmth, 1),
            },
        }, MerossJson.Default.LightPayload);
    }

    public static JsonElement ToggleCommand(bool on) => JsonSerializer.SerializeToElement(
        new TogglePayload { Togglex = new ToggleWire { Channel = 0, Onoff = on ? 1 : 0 } }, MerossJson.Default.TogglePayload);

    public static JsonElement Empty { get; } =
        JsonSerializer.SerializeToElement(new EmptyParams(), MerossJson.Default.EmptyParams);

    /// <summary>Reads a value that Meross sends either alone or as a list.</summary>
    public static T? First<T>(JsonElement json, JsonTypeInfo<T> type) where T : class
    {
        if (json.ValueKind == JsonValueKind.Array)
        {
            if (json.GetArrayLength() == 0) return null;
            json = json[0];
        }
        if (json.ValueKind != JsonValueKind.Object) return null;
        try { return json.Deserialize(type); }
        catch (JsonException) { return null; }
    }

    public static bool TryGet(JsonElement json, string name, out JsonElement value)
    {
        value = default;
        return json.ValueKind == JsonValueKind.Object && json.TryGetProperty(name, out value);
    }

    private static LightMode? Mode(int? capacity) => capacity switch
    {
        { } c when (c & Colour) != 0 => LightMode.Colour,
        { } c when (c & White) != 0 => LightMode.White,
        _ => null,
    };
}
