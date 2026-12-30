using Lumen.Core.Theming;
using Lumen.Services.Theming;

namespace Lumen.Services.Tests.Theming;

public sealed class StarterThemeTests
{
    [Fact]
    public void StarterThemeFile_DeserializesAndResolvesWithZeroIssues()
    {
        var path = Path.Combine(FindRepoRoot(), "themes", "starter", "theme.json");
        Assert.True(File.Exists(path), $"Starter theme file not found at {path}");

        var json = File.ReadAllText(path);
        var dto = ThemeFileDto.Deserialize(json);
        Assert.NotNull(dto);

        var result = ThemeResolver.Resolve(dto!.ToManifest());
        Assert.False(result.HasErrors, FormatIssues(result.Issues));
        Assert.Empty(result.Issues);
        Assert.Equal("my-first-theme", result.Theme.Id);
        Assert.Equal(BuiltInThemes.DefaultId, result.Theme.BaseId);
        Assert.False(result.Theme.IsBuiltIn);
    }

    [Fact]
    public void CreateStarterDto_ResolvesWithZeroIssues()
    {
        var dto = ThemeFileDto.CreateStarterDto();
        var result = ThemeResolver.Resolve(dto.ToManifest());

        Assert.False(result.HasErrors, FormatIssues(result.Issues));
        Assert.Empty(result.Issues);

        var roundTripped = ThemeFileDto.Deserialize(ThemeFileDto.Serialize(dto));
        Assert.NotNull(roundTripped);

        var roundTripResult = ThemeResolver.Resolve(roundTripped!.ToManifest());
        Assert.False(roundTripResult.HasErrors, FormatIssues(roundTripResult.Issues));
        Assert.Empty(roundTripResult.Issues);
    }

    private static string FindRepoRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "themes", "starter", "theme.json")))
                return dir.FullName;

            dir = dir.Parent;
        }

        throw new DirectoryNotFoundException("Could not find the repository root containing themes/starter/theme.json.");
    }

    private static string FormatIssues(IReadOnlyList<ThemeValidationIssue> issues) =>
        string.Join(Environment.NewLine, issues.Select(i => $"{i.Severity} at {i.Path}: {i.Message}"));
}
