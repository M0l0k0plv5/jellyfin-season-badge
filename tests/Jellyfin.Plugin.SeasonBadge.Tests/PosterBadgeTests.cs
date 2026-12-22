using Jellyfin.Plugin.SeasonBadge.Configuration;
using Jellyfin.Plugin.SeasonBadge.Posters;
using MediaBrowser.Controller.Drawing;
using Microsoft.Extensions.DependencyInjection;
using SkiaSharp;
using Xunit;

namespace Jellyfin.Plugin.SeasonBadge.Tests;

public class PosterBadgeTests
{
    [Fact]
    public void CompleteAndIncompleteBadgesFollowTheSettings()
    {
        PluginConfiguration config = new() { CompleteColor = "#112233", IncompleteColor = "broken", Position = "bottom-right" };
        Assert.Equal(new PosterBadge("✓ 13", "#112233", "bottom-right"), PosterBadge.For(Count(13, 13), config));
        Assert.Equal(new PosterBadge("11/13", PluginConfiguration.DefaultIncompleteColor, "bottom-right"), PosterBadge.For(Count(11, 13), config));
    }

    [Fact]
    public void NoBadgeWithoutCountsOrWhenCompleteOnesAreHidden()
    {
        PluginConfiguration config = new() { HideComplete = true };
        Assert.Null(PosterBadge.For(null, config));
        Assert.Null(PosterBadge.For(Count(0, 0), config));
        Assert.Null(PosterBadge.For(Count(5, 5), config));
        Assert.NotNull(PosterBadge.For(Count(4, 5), config));
    }

    [Fact]
    public void TheTagChangesWithTheBadgeOnly()
    {
        PosterBadge badge = new("4/5", "#c62828", "top-left");
        Assert.Equal(PosterBadgeService.Tag("a", badge), PosterBadgeService.Tag("a", badge with { }));
        Assert.NotEqual(PosterBadgeService.Tag("a", badge), PosterBadgeService.Tag("b", badge));
        Assert.NotEqual(PosterBadgeService.Tag("a", badge), PosterBadgeService.Tag("a", badge with { Text = "✓ 5" }));
        Assert.NotEqual(PosterBadgeService.Tag("a", badge), PosterBadgeService.Tag("a", badge with { Color = "#000000" }));
    }

    [Theory]
    [InlineData("top-left", 25, 25)]
    [InlineData("top-right", 375, 25)]
    [InlineData("bottom-left", 25, 575)]
    [InlineData("bottom-right", 375, 575)]
    public void DrawsIntoTheChosenCornerOnly(string position, int x, int y)
    {
        byte[]? drawn = PosterPainter.Draw(Poster(400, 600), SKEncodedImageFormat.Png, new PosterBadge("11/13", "#c62828", position));
        using SKBitmap result = SKBitmap.Decode(drawn);
        Assert.Equal((400, 600), (result.Width, result.Height));
        Assert.Equal(new SKColor(0xc6, 0x28, 0x28), result.GetPixel(x, y));
        Assert.Equal(SKColors.Blue, result.GetPixel(200, 300));
        Assert.Equal(SKColors.Blue, result.GetPixel(400 - x, 600 - y));
    }

    [Fact]
    public void TinyOrBrokenPicturesAreLeftAlone()
    {
        PosterBadge badge = new("✓ 5", "#2e7d32", "top-left");
        Assert.Null(PosterPainter.Draw(Poster(40, 60), SKEncodedImageFormat.Png, badge));
        Assert.Null(PosterPainter.Draw([1, 2, 3], SKEncodedImageFormat.Png, badge));
    }

    [Fact]
    public void EveryCharacterOfABadgeHasAnOutline()
    {
        foreach (char c in "0123456789/✓")
        {
            using SKPath? path = SKPath.ParseSvgPathData(Glyphs.All[c].Path);
            Assert.False(path is null || path.IsEmpty);
        }
    }

    [Fact]
    public void AnUnknownRegistrationOfTheImageProcessorIsLeftAlone()
    {
        ServiceCollection services = new();
        ImageProcessorProxy.Register(services);
        Assert.Empty(services);
        services.AddSingleton<IImageProcessor>(_ => null!);
        ImageProcessorProxy.Register(services);
        Assert.Single(services);
    }

    private static Counts Count(int have, int total) => new() { Have = have, Total = total };

    private static byte[] Poster(int width, int height)
    {
        using SKBitmap bitmap = new(width, height);
        bitmap.Erase(SKColors.Blue);
        using SKData data = bitmap.Encode(SKEncodedImageFormat.Png, 100);
        return data.ToArray();
    }
}
