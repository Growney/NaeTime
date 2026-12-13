using System.Net.Http.Json;
using NaeTime.Command.Abstractions;

namespace NaeTime.Client.BlazorWebApp.Client.Clients;

public class PilotCommandClient : IPilotCommandHandler
{
    private readonly HttpClient _http;

    public PilotCommandClient(HttpClient http)
    {
        _http = http ?? throw new ArgumentNullException(nameof(http));
    }

    private async Task PostNoContentAsync(string url)
    {
        using var res = await _http.PostAsync(url, null).ConfigureAwait(false);
        res.EnsureSuccessStatusCode();
    }

    /// <exception cref="InvalidOperationException">The server refused it; the message says why.</exception>
    private async Task PostOrThrowReasonAsync(string url)
    {
        using HttpResponseMessage res = await _http.PostAsync(url, null).ConfigureAwait(false);
        if (!res.IsSuccessStatusCode)
        {
            string reason = (await res.Content.ReadAsStringAsync().ConfigureAwait(false)).Trim().Trim('"');
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(reason) ? $"The server refused it ({(int)res.StatusCode})" : reason);
        }
    }

    public Task CreatePilot(Guid id, string? firstName, string? lastName, string? callSign, string? bindingPhrase, string? colour = null, string? email = null)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append($"/api/pilot/create?id={id}");
        if (!string.IsNullOrEmpty(firstName)) sb.Append($"&firstName={Uri.EscapeDataString(firstName)}");
        if (!string.IsNullOrEmpty(lastName)) sb.Append($"&lastName={Uri.EscapeDataString(lastName)}");
        if (!string.IsNullOrEmpty(callSign)) sb.Append($"&callSign={Uri.EscapeDataString(callSign)}");
        if (!string.IsNullOrEmpty(bindingPhrase)) sb.Append($"&bindingPhrase={Uri.EscapeDataString(bindingPhrase)}");
        if (!string.IsNullOrEmpty(colour)) sb.Append($"&colour={Uri.EscapeDataString(colour)}");
        if (!string.IsNullOrWhiteSpace(email)) sb.Append($"&email={Uri.EscapeDataString(email)}");
        return PostOrThrowReasonAsync(sb.ToString());
    }

    public Task LinkOnlinePilot(Guid id, Guid? onlinePilotId)
        => PostOrThrowReasonAsync($"/api/pilot/link-online?id={id}{(onlinePilotId is Guid online ? $"&onlinePilotId={online}" : null)}");

    public Task ChangePilotEmail(Guid id, string? email)
    {
        var url = $"/api/pilot/change-email?id={id}";
        if (!string.IsNullOrWhiteSpace(email)) url += $"&email={Uri.EscapeDataString(email)}";
        return PostOrThrowReasonAsync(url);
    }

    public Task RenamePilot(Guid id, string? firstName, string? lastName)
    {
        var sb = new System.Text.StringBuilder();
        sb.Append($"/api/pilot/rename?id={id}");
        if (!string.IsNullOrEmpty(firstName)) sb.Append($"&firstName={Uri.EscapeDataString(firstName)}");
        if (!string.IsNullOrEmpty(lastName)) sb.Append($"&lastName={Uri.EscapeDataString(lastName)}");
        return PostNoContentAsync(sb.ToString());
    }

    public Task ChangePilotCallsign(Guid id, string? callSign)
    {
        var url = $"/api/pilot/change-callsign?id={id}";
        if (!string.IsNullOrEmpty(callSign)) url += $"&callSign={Uri.EscapeDataString(callSign)}";
        return PostNoContentAsync(url);
    }

    public Task ChangePilotColour(Guid id, string? colour)
    {
        var url = $"/api/pilot/change-colour?id={id}";
        if (!string.IsNullOrEmpty(colour)) url += $"&colour={Uri.EscapeDataString(colour)}";
        return PostNoContentAsync(url);
    }

    public Task ChangePilotBindingPhrase(Guid id, string bindingPhrase)
    {
        var url = $"/api/pilot/change-binding?id={id}&bindingPhrase={Uri.EscapeDataString(bindingPhrase)}";
        return PostNoContentAsync(url);
    }

    public Task RemovePilotBindingPhrase(Guid id)
    {
        var url = $"/api/pilot/remove-binding?id={id}";
        return PostNoContentAsync(url);
    }
}
