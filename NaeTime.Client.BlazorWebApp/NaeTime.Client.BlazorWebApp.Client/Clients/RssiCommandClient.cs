using NaeTime.Command.Abstractions;

namespace NaeTime.Client.BlazorWebApp.Client.Clients;

public class RssiCommandClient : IRssiCommandHandler
{
    private readonly HttpClient _http;

    public RssiCommandClient(HttpClient http)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
    }

    public async Task DeleteRaceRssi(Guid raceId)
    {
        using HttpResponseMessage res = await _http.PostAsync($"/api/rssi/delete-race?raceId={raceId}", null).ConfigureAwait(false);
        res.EnsureSuccessStatusCode();
    }

    public async Task SetRssiPracticeBufferLength(TimeSpan length)
    {
        using HttpResponseMessage res = await _http.PostAsync($"/api/rssi/practice-buffer?seconds={(long)length.TotalSeconds}", null).ConfigureAwait(false);
        res.EnsureSuccessStatusCode();
    }
}
