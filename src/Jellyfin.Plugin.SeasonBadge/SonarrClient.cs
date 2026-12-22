using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace Jellyfin.Plugin.SeasonBadge;

/// <summary>
/// A failure the user can act on, e.g. a wrong API key or a series that isn't in Sonarr.
/// </summary>
public sealed class SonarrException : Exception
{
    public SonarrException(string message, Exception? inner = null)
        : base(message, inner)
    {
    }
}

/// <summary>
/// Result of asking Sonarr to search for missing episodes.
/// </summary>
/// <param name="Queued">Episodes Sonarr will search for.</param>
/// <param name="Unmatched">Missing episodes with no matching season/episode number in Sonarr.</param>
public sealed record SonarrSearchResult(int Queued, int Unmatched);

/// <summary>
/// Minimal Sonarr v3 API client: look up a series by TheTVDB id and start an episode search.
/// </summary>
public sealed class SonarrClient
{
    private readonly HttpClient _http;
    private readonly Uri _baseUri;
    private readonly string _apiKey;

    public SonarrClient(HttpClient http, Uri baseUri, string apiKey)
    {
        _http = http;
        _baseUri = baseUri;
        _apiKey = apiKey;
    }

    /// <summary>
    /// Parses a Sonarr base URL (http or https, may include a URL base like /sonarr).
    /// </summary>
    public static bool TryParseBaseUri(string? value, out Uri baseUri)
    {
        baseUri = null!;
        if (string.IsNullOrWhiteSpace(value)
            || !Uri.TryCreate(value.Trim(), UriKind.Absolute, out Uri? uri)
            || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            || !string.IsNullOrEmpty(uri.Query)
            || !string.IsNullOrEmpty(uri.Fragment))
        {
            return false;
        }

        string text = uri.GetLeftPart(UriPartial.Path);
        baseUri = new Uri(text.EndsWith('/') ? text : text + "/");
        return true;
    }

    /// <summary>
    /// Whether two base URLs are the same Sonarr, so that a key saved for one may be sent to the other.
    /// </summary>
    public static bool IsSameServer(string? saved, Uri baseUri) =>
        TryParseBaseUri(saved, out Uri savedUri) && savedUri == baseUri;

    /// <summary>
    /// Returns the Sonarr version, to check URL and API key.
    /// </summary>
    public async Task<string> GetVersionAsync(CancellationToken cancellationToken)
    {
        SystemStatus? status = await SendAsync<SystemStatus>(HttpMethod.Get, "api/v3/system/status", null, cancellationToken).ConfigureAwait(false);
        return status?.Version ?? "unknown";
    }

    /// <summary>
    /// Starts a Sonarr search for the given season/episode numbers of a series.
    /// </summary>
    public async Task<SonarrSearchResult> SearchAsync(int tvdbId, IReadOnlyCollection<(int Season, int Episode)> missing, CancellationToken cancellationToken)
    {
        List<SonarrSeries>? series = await SendAsync<List<SonarrSeries>>(
            HttpMethod.Get, "api/v3/series?tvdbId=" + tvdbId, null, cancellationToken).ConfigureAwait(false);
        // Older Sonarr versions ignore the filter and answer with every series: only the same id counts.
        SonarrSeries? match = series?.FirstOrDefault(s => s.TvdbId == tvdbId);
        if (match is null)
        {
            throw new SonarrException("This series is not in Sonarr.");
        }

        List<SonarrEpisode>? episodes = await SendAsync<List<SonarrEpisode>>(
            HttpMethod.Get, "api/v3/episode?seriesId=" + match.Id, null, cancellationToken).ConfigureAwait(false);
        Dictionary<(int, int), SonarrEpisode> byNumber = new();
        foreach (SonarrEpisode e in episodes ?? new List<SonarrEpisode>())
        {
            byNumber.TryAdd((e.SeasonNumber, e.EpisodeNumber), e);
        }

        List<int> ids = new();
        int unmatched = 0;
        foreach ((int season, int episode) in missing.Distinct())
        {
            if (!byNumber.TryGetValue((season, episode), out SonarrEpisode? e))
            {
                unmatched++;
            }
            else if (!e.HasFile)
            {
                ids.Add(e.Id);
            }
        }

        if (ids.Count > 0)
        {
            await SendAsync<object>(
                HttpMethod.Post, "api/v3/command", new SearchCommand("EpisodeSearch", ids), cancellationToken).ConfigureAwait(false);
        }

        return new SonarrSearchResult(ids.Count, unmatched);
    }

    private async Task<T?> SendAsync<T>(HttpMethod method, string path, object? body, CancellationToken cancellationToken)
    {
        using HttpRequestMessage request = new(method, new Uri(_baseUri, path));
        request.Headers.Add("X-Api-Key", _apiKey);
        if (body is not null)
        {
            request.Content = JsonContent.Create(body);
        }

        HttpResponseMessage response;
        try
        {
            response = await _http.SendAsync(request, cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is HttpRequestException || (ex is TaskCanceledException && !cancellationToken.IsCancellationRequested))
        {
            throw new SonarrException("Sonarr is not reachable at " + _baseUri + ".", ex);
        }

        using (response)
        {
            if (response.StatusCode == System.Net.HttpStatusCode.Unauthorized)
            {
                throw new SonarrException("Sonarr rejected the API key.");
            }

            if (!response.IsSuccessStatusCode)
            {
                throw new SonarrException("Sonarr answered " + (int)response.StatusCode + " " + response.ReasonPhrase + ".");
            }

            try
            {
                return await response.Content.ReadFromJsonAsync<T>(cancellationToken).ConfigureAwait(false);
            }
            catch (System.Text.Json.JsonException ex)
            {
                throw new SonarrException("The URL doesn't point to Sonarr (unexpected response).", ex);
            }
        }
    }

    private sealed record SystemStatus([property: JsonPropertyName("version")] string? Version);

    private sealed record SonarrSeries(
        [property: JsonPropertyName("id")] int Id,
        [property: JsonPropertyName("tvdbId")] int TvdbId);

    private sealed record SonarrEpisode(
        [property: JsonPropertyName("id")] int Id,
        [property: JsonPropertyName("seasonNumber")] int SeasonNumber,
        [property: JsonPropertyName("episodeNumber")] int EpisodeNumber,
        [property: JsonPropertyName("hasFile")] bool HasFile);

    private sealed record SearchCommand(
        [property: JsonPropertyName("name")] string Name,
        [property: JsonPropertyName("episodeIds")] IReadOnlyList<int> EpisodeIds);
}
