namespace NaeTime.Online.Client;

public class NaeTimeOnlineOptions
{
    public const string SectionName = "NaeTimeOnline";

    /// <summary>The address of NaeTime Online.</summary>
    public string Url { get; set; } = "https://localhost:7190";

    /// <summary>How this device is named online when it times a session. Defaults to the machine name.</summary>
    public string? DeviceName { get; set; }

    public string BaseUrl => Url.TrimEnd('/');
    public string GetUrl(string path) => $"{BaseUrl}/{path.TrimStart('/')}";
}
