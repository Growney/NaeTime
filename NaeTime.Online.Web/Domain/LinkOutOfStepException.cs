namespace NaeTime.Online.Web.Domain;

/// <summary>
/// The device sent a change that doesn't fit what NaeTime Online has for the link, such as a lap between detections it doesn't have,
/// so some of its changes went missing. The device starts the link again from what it has now.
/// </summary>
public class LinkOutOfStepException(string message) : InvalidOperationException(message);
