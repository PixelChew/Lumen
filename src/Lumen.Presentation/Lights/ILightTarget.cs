using Lumen.Core;

namespace Lumen.Presentation.Lights;

/// <summary>What a set of light controls acts on: the real lights, or a routine being edited.</summary>
internal interface ILightTarget
{
    LightLook Look(IReadOnlyList<string> bulbIds);
    void Change(string key, IReadOnlyList<string> bulbIds, LightChange change);
    /// <summary>Whether Daylight is offered among the whites.</summary>
    bool HasDaylight { get; }
    bool Follows(IReadOnlyList<string> bulbIds);
    void Follow(string key, IReadOnlyList<string> all, IReadOnlyList<string> now);
}
