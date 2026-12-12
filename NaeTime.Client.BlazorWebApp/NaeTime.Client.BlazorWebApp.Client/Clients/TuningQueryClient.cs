using System.Net.Http.Json;
using NaeTime.Query.Abstractions;
using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Client.BlazorWebApp.Client.Clients;

public class TuningQueryClient : ITuningQueryHandler
{
    private readonly HttpClient _http;

    public TuningQueryClient(HttpClient http)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
    }

    private async Task<T?> GetFromJsonOrNullAsync<T>(string url)
    {
        using var res = await _http.GetAsync(url).ConfigureAwait(false);
        if (res.StatusCode == System.Net.HttpStatusCode.NotFound)
            return default;

        res.EnsureSuccessStatusCode();
        return await res.Content.ReadFromJsonAsync<T>().ConfigureAwait(false);
    }

    public async Task<IEnumerable<TuningProfileSummary>> GetProfiles()
        => await GetFromJsonOrNullAsync<List<TuningProfileSummary>>("/api/tuning/profiles").ConfigureAwait(false) ?? [];

    public Task<TuningProfile?> GetProfile(Guid id)
        => GetFromJsonOrNullAsync<TuningProfile>($"/api/tuning/profile/{id}");

    public Task<TuningProfile?> GetActiveProfile()
        => GetFromJsonOrNullAsync<TuningProfile>("/api/tuning/active");
}
