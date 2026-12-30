namespace Lumen.Presentation.Screens;

/// <summary>What a step of the tour points at.</summary>
public enum TourTarget { FirstLight, SecondLight, Room, Pager, Weather, Music, System, Pencil, None }

public sealed record TourStep(int Number, string Title, string Detail, TourTarget Target)
{
    public bool IsLast => Target == TourTarget.None;
    public bool HasBack => Number > 1 && !IsLast;

    /// <summary>Words from the approved pictures.</summary>
    public static IReadOnlyList<TourStep> All { get; } = Make(
        ("Tap a light to turn it on or off", TourTarget.FirstLight),
        ("Press and hold to change one light", TourTarget.SecondLight),
        ("These controls change every light", TourTarget.Room),
        ("Swipe to see the other screens", TourTarget.Pager),
        ("See the weather today and this week", TourTarget.Weather),
        ("Control the music already playing", TourTarget.Music),
        ("Check Wi-Fi, battery and settings", TourTarget.System),
        ("Tap the pencil to change Home", TourTarget.Pencil));

    private static IReadOnlyList<TourStep> Make(params (string Title, TourTarget Target)[] steps) =>
        [.. steps.Select((s, i) => new TourStep(i + 1, s.Title, $"{i + 1} of {steps.Length}", s.Target)),
            new TourStep(steps.Length + 1, "You're ready to go", "Enjoy your lights", TourTarget.None)];
}