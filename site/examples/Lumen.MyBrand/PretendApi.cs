using System.Collections.Concurrent;
using Lumen.Core;

namespace Lumen.MyBrand;

/// <summary>Two pretend lights, so you can see your brand in Lumen before you own a bulb. Swap this for your own.</summary>
public sealed class PretendApi : IMyBrandApi
{
    private readonly ConcurrentDictionary<string, LightState> _lights = new()
    {
        ["pretend-1"] = new(IsOn: true, Brightness: 80, LightMode.White, 255, 255, 255, Warmth: 30),
        ["pretend-2"] = new(IsOn: false, Brightness: 50, LightMode.Colour, 43, 85, 255, Warmth: 50),
    };

    public Task<IReadOnlyList<Bulb>> FindAsync(CancellationToken ct) => Task.FromResult<IReadOnlyList<Bulb>>(
    [
        new Bulb("pretend-1", "Pretend light 1", "Pretend", "1.0"),
        new Bulb("pretend-2", "Pretend light 2", "Pretend", "1.0"),
    ]);

    public Task<LightState?> ReadAsync(string id, CancellationToken ct) =>
        Task.FromResult(_lights.TryGetValue(id, out var state) ? state : null);

    public async Task ChangeAsync(string id, LightChange change, CancellationToken ct)
    {
        await Task.Delay(100, ct).ConfigureAwait(false);
        var now = _lights[id];
        if (change.IsOn is { } on) now = now with { IsOn = on };
        if (change.Brightness is { } brightness) now = now with { Brightness = brightness };
        if (change.Colour is { } c) now = now with { Mode = LightMode.Colour, R = c.R, G = c.G, B = c.B };
        if (change.Warmth is { } warmth) now = now with { Mode = LightMode.White, Warmth = warmth };
        _lights[id] = now;
    }

    public Task BlinkAsync(string id, CancellationToken ct) => Task.CompletedTask;
}
