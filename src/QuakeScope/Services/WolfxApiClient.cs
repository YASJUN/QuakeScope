using System.Net.Http;
using System.Text.Json;
using QuakeScope.Models;

namespace QuakeScope.Services;

public sealed class WolfxApiClient : IDisposable
{
    private const string BaseUrl = "https://api.wolfx.jp/";
    private readonly HttpClient _httpClient = new()
    {
        BaseAddress = new Uri(BaseUrl),
        Timeout = TimeSpan.FromSeconds(12)
    };

    public WolfxApiClient()
    {
        _httpClient.DefaultRequestHeaders.UserAgent.ParseAdd("QuakeScope/0.1 (+desktop earthquake viewer)");
        _httpClient.DefaultRequestHeaders.Accept.ParseAdd("application/json");
    }

    public async Task<ApiLoadResult> FetchAsync(CancellationToken cancellationToken)
    {
        var errors = new List<string>();
        var requests = new[]
        {
            FetchListAsync("CENC", "cenc_eqlist.json", cancellationToken),
            FetchListAsync("JMA", "jma_eqlist.json", cancellationToken),
            FetchEewAsync("CENC EEW", "cenc_eew.json", cancellationToken),
            FetchEewAsync("JMA EEW", "jma_eew.json", cancellationToken),
            FetchEewAsync("四川 EEW", "sc_eew.json", cancellationToken)
        };

        var results = await Task.WhenAll(requests.Select(async request =>
        {
            try
            {
                return await request;
            }
            catch (Exception exception) when (exception is HttpRequestException or TaskCanceledException or
                                              InvalidOperationException or JsonException)
            {
                lock (errors) errors.Add(exception.Message);
                return Array.Empty<Earthquake>();
            }
        }));

        var combined = results.SelectMany(item => item)
            .Where(item => !string.IsNullOrWhiteSpace(item.EventId) && item.OriginTime != DateTimeOffset.MinValue)
            .OrderByDescending(item => item.OriginTime)
            .ToList();
        return new ApiLoadResult(combined, errors, DateTimeOffset.Now);
    }

    private async Task<IReadOnlyList<Earthquake>> FetchListAsync(
        string source, string endpoint, CancellationToken cancellationToken)
    {
        var json = await GetAsync(endpoint, cancellationToken);
        return WolfxJsonParser.ParseEarthquakeList(source, json);
    }

    private async Task<IReadOnlyList<Earthquake>> FetchEewAsync(
        string source, string endpoint, CancellationToken cancellationToken)
    {
        var json = await GetAsync(endpoint, cancellationToken);
        var warning = WolfxJsonParser.TryParseEarlyWarning(source, json);
        return warning is null ? [] : [warning];
    }

    private async Task<string> GetAsync(string endpoint, CancellationToken cancellationToken)
    {
        using var response = await _httpClient.GetAsync(endpoint, cancellationToken);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(cancellationToken);
    }

    public void Dispose() => _httpClient.Dispose();
}
