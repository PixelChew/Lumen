using Lumen.Core;

namespace Lumen.MyBrand;

/// <summary>The four things Lumen needs a brand to do. This is the part you write.</summary>
public interface IMyBrandApi
{
    /// <summary>Every light the brand knows about. Each ID has to stay the same each time.</summary>
    Task<IReadOnlyList<Bulb>> FindAsync(CancellationToken ct);

    /// <summary>How one light is set now. Null when it cannot be reached, such as when it is off at the wall.</summary>
    Task<LightState?> ReadAsync(string id, CancellationToken ct);

    /// <summary>Changes one light. Anything null in the change stays as it is. Throw if it did not work.</summary>
    Task ChangeAsync(string id, LightChange change, CancellationToken ct);

    /// <summary>Flashes one light so it can be found, then puts it back as it was.</summary>
    Task BlinkAsync(string id, CancellationToken ct);
}
