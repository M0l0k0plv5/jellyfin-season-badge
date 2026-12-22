using Xunit;

namespace Jellyfin.Plugin.SeasonBadge.Tests;

public class PlaceholderServiceTests
{
    private static readonly Guid Library = Guid.NewGuid();

    [Fact]
    public void ReadsTheLibrariesOfTheTmdbPlugin()
    {
        TmdbConfig config = new() { ImportMissingEpisodes = true, EnabledMissingEpisodeLibraries = [Library.ToString("N"), "broken"] };
        Assert.Equal(new[] { Library }, PlaceholderService.ReadTmdbLibraries(config));
    }

    [Fact]
    public void LibrariesDoNotCountWhileMissingEpisodesAreOff()
    {
        TmdbConfig config = new() { ImportMissingEpisodes = false, EnabledMissingEpisodeLibraries = [Library.ToString("N")] };
        Assert.Empty(PlaceholderService.ReadTmdbLibraries(config));
    }

    [Fact]
    public void AnotherOrMissingPluginIsNoError()
    {
        Assert.Empty(PlaceholderService.ReadTmdbLibraries(null));
        Assert.Empty(PlaceholderService.ReadTmdbLibraries(new object()));
    }

    private sealed class TmdbConfig
    {
        public bool ImportMissingEpisodes { get; set; }

        public string[] EnabledMissingEpisodeLibraries { get; set; } = [];
    }
}
