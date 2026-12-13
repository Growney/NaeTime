using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using System.Text.Json;

namespace NaeTime.Online.Client.Authentication;

internal sealed record StoredOnlineAccount(string ServerUrl, string AccessToken, string? RefreshToken, DateTime AccessTokenExpiresUtc, string? UserId, string? UserName);

/// <summary>
/// Keeps the device's NaeTime Online tokens in a file encrypted with ASP.NET Core data protection. Tokens are secrets, so they're kept
/// out of the event store, where they'd be kept forever.
/// </summary>
public sealed class OnlineTokenStore
{
    private readonly IDataProtector _protector;
    private readonly string _path;
    private readonly ILogger<OnlineTokenStore> _logger;

    public OnlineTokenStore(IDataProtectionProvider dataProtectionProvider, IHostEnvironment environment, ILogger<OnlineTokenStore> logger)
    {
        _protector = dataProtectionProvider.CreateProtector("NaeTime.Online.Client.Tokens");
        _path = Path.Combine(environment.ContentRootPath, "naetime-online.dat");
        _logger = logger;
    }

    internal StoredOnlineAccount? Load()
    {
        if (!File.Exists(_path))
        {
            return null;
        }
        try
        {
            byte[] json = _protector.Unprotect(File.ReadAllBytes(_path));
            return JsonSerializer.Deserialize<StoredOnlineAccount>(json);
        }
        catch (Exception ex)
        {
            // Most likely the data protection keys changed; the device just has to sign in again.
            _logger.LogWarning(ex, "Couldn't read the stored NaeTime Online sign in");
            return null;
        }
    }

    internal void Save(StoredOnlineAccount account) => File.WriteAllBytes(_path, _protector.Protect(JsonSerializer.SerializeToUtf8Bytes(account)));

    internal void Clear()
    {
        if (File.Exists(_path))
        {
            File.Delete(_path);
        }
    }
}
