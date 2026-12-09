using MudBlazor;
using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Client.BlazorWebApp.Client.Components.Hardware;

/// <summary>How a timer's clock synchronisation is shown, so it looks the same everywhere.</summary>
public static class ClockSyncStatusDisplay
{
    /// <summary>
    /// Green when synchronised by round trip (sub millisecond), blue when only from timestamps the timer sends (a millisecond or
    /// two), amber when not synchronised (its passes are timed from when they reach the server).
    /// </summary>
    public static Color Color(TimerClockSync? sync) => sync switch
    {
        { IsSynchronised: true, IsRoundTrip: true } => MudBlazor.Color.Success,
        { IsSynchronised: true } => MudBlazor.Color.Info,
        _ => MudBlazor.Color.Warning,
    };

    public static string Text(TimerClockSync? sync) => sync switch
    {
        { IsSynchronised: true, IsRoundTrip: true } => "Synchronised",
        { IsSynchronised: true } => "Synchronised (one way)",
        _ => "Not synchronised",
    };

    /// <summary>The status with its accuracy, e.g. "Synchronised ±0.45 ms".</summary>
    public static string Describe(TimerClockSync? sync)
        => sync?.UncertaintyMs is double uncertainty ? $"{Text(sync)} ±{uncertainty:0.00} ms" : Text(sync);
}
