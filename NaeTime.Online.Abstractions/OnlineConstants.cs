namespace NaeTime.Online.Abstractions;

public static class OnlineConstants
{
    /// <summary>The OAuth client the NaeTime client signs in to NaeTime Online as. It's a public client using the device authorization flow.</summary>
    public const string ClientId = "naetime-client";

    /// <summary>Lets a signed in NaeTime client list the clubs and sessions the user organises, publish and start sessions and sync timing.</summary>
    public const string SyncScope = "naetime.sync";

    public const string DeviceAuthorizationPath = "connect/device";
    public const string TokenPath = "connect/token";
    public const string VerificationPath = "connect/verify";
}
