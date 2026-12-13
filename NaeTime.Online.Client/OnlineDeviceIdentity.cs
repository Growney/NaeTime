using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace NaeTime.Online.Client;

/// <summary>
/// Identifies this device to NaeTime Online, which lets only the device timing a session publish to it. Kept in a file next to the
/// app, so it stays the same across restarts and sign ins; it isn't a secret.
/// </summary>
public sealed class OnlineDeviceIdentity
{
    private readonly string _path;
    private readonly ILogger<OnlineDeviceIdentity> _logger;
    private readonly Lock _lock = new();
    private Guid? _deviceId;

    public OnlineDeviceIdentity(IHostEnvironment environment, IOptions<NaeTimeOnlineOptions> options, ILogger<OnlineDeviceIdentity> logger)
    {
        _path = Path.Combine(environment.ContentRootPath, "naetime-online-device.id");
        _logger = logger;
        DeviceName = string.IsNullOrWhiteSpace(options.Value.DeviceName) ? Environment.MachineName : options.Value.DeviceName.Trim();
    }

    /// <summary>How this device is named online.</summary>
    public string DeviceName { get; }

    public Guid DeviceId
    {
        get
        {
            lock (_lock)
            {
                return _deviceId ??= LoadOrCreate();
            }
        }
    }

    private Guid LoadOrCreate()
    {
        try
        {
            if (File.Exists(_path) && Guid.TryParse(File.ReadAllText(_path).Trim(), out Guid stored) && stored != Guid.Empty)
            {
                return stored;
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _logger.LogWarning(ex, "Couldn't read this device's NaeTime Online id from {Path}", _path);
        }

        Guid created = Guid.NewGuid();
        try
        {
            File.WriteAllText(_path, created.ToString());
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Still used for now; the sessions it starts can't be published to after a restart until they're started again.
            _logger.LogWarning(ex, "Couldn't save this device's NaeTime Online id to {Path}", _path);
        }
        return created;
    }
}
