using System.Net;
using System.Text;
using System.Text.Json;
using Xunit;

namespace Jellyfin.Plugin.SeasonBadge.Tests;

public class SonarrClientTests
{
    private sealed class FakeSonarr : HttpMessageHandler
    {
        public List<(string Method, string Path, string? ApiKey, string? Body)> Requests { get; } = new();

        public Func<HttpRequestMessage, (HttpStatusCode, string)> Respond { get; set; } = _ => (HttpStatusCode.OK, "{}");

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            string? body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            request.Headers.TryGetValues("X-Api-Key", out IEnumerable<string>? keys);
            Requests.Add((request.Method.Method, request.RequestUri!.PathAndQuery, keys?.FirstOrDefault(), body));
            (HttpStatusCode code, string json) = Respond(request);
            return new HttpResponseMessage(code) { Content = new StringContent(json, Encoding.UTF8, "application/json") };
        }
    }

    private static (SonarrClient Client, FakeSonarr Fake) Create(string url = "http://nas:8989/sonarr")
    {
        FakeSonarr fake = new();
        Assert.True(SonarrClient.TryParseBaseUri(url, out Uri baseUri));
        return (new SonarrClient(new HttpClient(fake), baseUri, "secret"), fake);
    }

    [Theory]
    [InlineData("http://localhost:8989", "http://localhost:8989/")]
    [InlineData(" https://nas/sonarr/ ", "https://nas/sonarr/")]
    [InlineData("http://nas:8989/sonarr", "http://nas:8989/sonarr/")]
    public void ParsesBaseUrls(string input, string expected)
    {
        Assert.True(SonarrClient.TryParseBaseUri(input, out Uri uri));
        Assert.Equal(expected, uri.ToString());
    }

    [Theory]
    [InlineData("")]
    [InlineData("localhost:8989")]
    [InlineData("ftp://nas")]
    [InlineData("file:///etc/passwd")]
    [InlineData("http://nas:8989/?apikey=x")]
    public void RejectsInvalidUrls(string input)
    {
        Assert.False(SonarrClient.TryParseBaseUri(input, out _));
    }

    [Fact]
    public async Task SearchesOnlyMissingEpisodesWithoutFiles()
    {
        (SonarrClient client, FakeSonarr fake) = Create();
        fake.Respond = req => req.RequestUri!.AbsolutePath switch
        {
            "/sonarr/api/v3/series" => (HttpStatusCode.OK, """[{"id":7,"tvdbId":12345}]"""),
            "/sonarr/api/v3/episode" => (HttpStatusCode.OK, """
                [{"id":101,"seasonNumber":1,"episodeNumber":1,"hasFile":true},
                 {"id":102,"seasonNumber":1,"episodeNumber":2,"hasFile":false},
                 {"id":103,"seasonNumber":2,"episodeNumber":1,"hasFile":false}]
                """),
            _ => (HttpStatusCode.Created, """{"id":1,"name":"EpisodeSearch"}""")
        };

        SonarrSearchResult result = await client.SearchAsync(12345, new[] { (1, 1), (1, 2), (2, 1), (3, 9) }, CancellationToken.None);

        Assert.Equal(new SonarrSearchResult(2, 1), result);
        Assert.All(fake.Requests, r => Assert.Equal("secret", r.ApiKey));
        Assert.Equal("/sonarr/api/v3/series?tvdbId=12345", fake.Requests[0].Path);
        Assert.Equal("/sonarr/api/v3/episode?seriesId=7", fake.Requests[1].Path);
        (string method, string path, _, string? body) = fake.Requests[2];
        Assert.Equal(("POST", "/sonarr/api/v3/command"), (method, path));
        using JsonDocument doc = JsonDocument.Parse(body!);
        Assert.Equal("EpisodeSearch", doc.RootElement.GetProperty("name").GetString());
        Assert.Equal(new[] { 102, 103 }, doc.RootElement.GetProperty("episodeIds").EnumerateArray().Select(e => e.GetInt32()));
    }

    [Fact]
    public async Task NoCommandWhenNothingToSearch()
    {
        (SonarrClient client, FakeSonarr fake) = Create();
        fake.Respond = req => req.RequestUri!.AbsolutePath.EndsWith("/series", StringComparison.Ordinal)
            ? (HttpStatusCode.OK, """[{"id":7,"tvdbId":1}]""")
            : (HttpStatusCode.OK, """[{"id":101,"seasonNumber":1,"episodeNumber":1,"hasFile":true}]""");

        SonarrSearchResult result = await client.SearchAsync(1, new[] { (1, 1) }, CancellationToken.None);

        Assert.Equal(new SonarrSearchResult(0, 0), result);
        Assert.Equal(2, fake.Requests.Count);
    }

    [Fact]
    public async Task SeriesNotInSonarr()
    {
        (SonarrClient client, FakeSonarr fake) = Create();
        fake.Respond = _ => (HttpStatusCode.OK, "[]");

        SonarrException ex = await Assert.ThrowsAsync<SonarrException>(() => client.SearchAsync(1, new[] { (1, 1) }, CancellationToken.None));
        Assert.Contains("not in Sonarr", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NeverSearchesAnotherSeries()
    {
        (SonarrClient client, FakeSonarr fake) = Create();
        fake.Respond = _ => (HttpStatusCode.OK, """[{"id":7,"tvdbId":999}]""");

        await Assert.ThrowsAsync<SonarrException>(() => client.SearchAsync(1, new[] { (1, 1) }, CancellationToken.None));
        Assert.Single(fake.Requests);
    }

    [Theory]
    [InlineData("http://nas:8989", "http://NAS:8989/", true)]
    [InlineData("http://nas:8989", "http://other:8989", false)]
    [InlineData("http://nas:8989/sonarr", "http://nas:8989", false)]
    [InlineData("", "http://nas:8989", false)]
    public void SavedKeyOnlyForSavedServer(string saved, string entered, bool same)
    {
        Assert.True(SonarrClient.TryParseBaseUri(entered, out Uri uri));
        Assert.Equal(same, SonarrClient.IsSameServer(saved, uri));
    }

    [Fact]
    public async Task WrongApiKey()
    {
        (SonarrClient client, FakeSonarr fake) = Create();
        fake.Respond = _ => (HttpStatusCode.Unauthorized, "");

        SonarrException ex = await Assert.ThrowsAsync<SonarrException>(() => client.GetVersionAsync(CancellationToken.None));
        Assert.Contains("API key", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task NotSonarr()
    {
        (SonarrClient client, FakeSonarr fake) = Create();
        fake.Respond = _ => (HttpStatusCode.OK, "<html>login</html>");

        SonarrException ex = await Assert.ThrowsAsync<SonarrException>(() => client.GetVersionAsync(CancellationToken.None));
        Assert.Contains("doesn't point to Sonarr", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Version()
    {
        (SonarrClient client, FakeSonarr fake) = Create();
        fake.Respond = _ => (HttpStatusCode.OK, """{"version":"4.0.15.2941"}""");

        Assert.Equal("4.0.15.2941", await client.GetVersionAsync(CancellationToken.None));
        Assert.Equal("/sonarr/api/v3/system/status", fake.Requests.Single().Path);
    }
}
