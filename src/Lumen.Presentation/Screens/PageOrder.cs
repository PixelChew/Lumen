namespace Lumen.Presentation.Screens;

/// <summary>The pages that can be reordered. Lights that do not fit on Home follow it on pages of their own.</summary>
public enum AppPage { Home, Routines, Music, Weather, Movies, System }

public sealed class PageChoice(AppPage page, string title, string detail, string glyph)
{
    public AppPage Page { get; } = page;
    public string Title { get; } = title;
    public string Detail { get; } = detail;
    public string Glyph { get; } = glyph;
    public override string ToString() => Title;
}

public static class PageOrder
{
    public static IReadOnlyList<AppPage> Default { get; } = [AppPage.Home, AppPage.Routines, AppPage.Music, AppPage.Weather, AppPage.Movies, AppPage.System];

    /// <summary>
    /// The saved order. Names that are not known are skipped, and missing pages go at the end. Routines is newer than
    /// some saved orders, and goes after Home in those.
    /// </summary>
    public static IReadOnlyList<AppPage> From(IReadOnlyList<string> saved)
    {
        List<AppPage> pages = [.. saved.SelectMany(name => Default.Where(p => p.ToString() == name)).Distinct()];
        if (pages.Contains(AppPage.Home) && !pages.Contains(AppPage.Routines))
            pages.Insert(pages.IndexOf(AppPage.Home) + 1, AppPage.Routines);
        return [.. pages.Concat(Default).Distinct()];
    }

    public static PageChoice Describe(AppPage page) => page switch
    {
        AppPage.Home => new(page, "Home", "Other light pages stay with it", "\uE80F"),
        AppPage.Routines => new(page, "Routines", "", "\uE945"),
        AppPage.Music => new(page, "Music", "", "\uEC4F"),
        AppPage.Weather => new(page, "Weather", "", "\uE706"),
        AppPage.Movies => new(page, "Movies & TV", "", "\uE8B2"),
        _ => new(page, "System", "", "\uE770"),
    };
}
