namespace NaeTime.Online.Client;

/// <summary>The device isn't signed in to NaeTime Online, or its sign in has expired.</summary>
public class OnlineNotConnectedException() : InvalidOperationException("Sign in to NaeTime Online first.");

/// <summary>The link no longer exists online: the club session was linked to another session or removed.</summary>
public class OnlineLinkRemovedException() : InvalidOperationException("This session is no longer linked in NaeTime Online. Link it again to carry on syncing.");

/// <summary>NaeTime Online found the link's events don't fit what it has (some went missing), so the device starts the link again.</summary>
public class OnlineSyncOutOfStepException(string? detail) : InvalidOperationException($"NaeTime Online is out of step with this device{(string.IsNullOrWhiteSpace(detail) ? "" : $": {detail}")}");
