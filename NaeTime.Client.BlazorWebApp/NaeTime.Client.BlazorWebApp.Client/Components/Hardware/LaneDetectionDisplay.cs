using MudBlazor;
using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Client.BlazorWebApp.Client.Components.Hardware;

/// <summary>How lane detection states and peak verdicts are shown.</summary>
public static class LaneDetectionDisplay
{
    public static string Name(LaneActivity activity) => activity switch
    {
        LaneActivity.Empty => "No drone",
        LaneActivity.Powered => "Drone on",
        LaneActivity.Flying => "Flying",
        LaneActivity.Passing => "Over gate",
        _ => "Unknown",
    };

    public static string Description(LaneActivity activity) => activity switch
    {
        LaneActivity.Empty => "Nothing on this frequency: RSSI is at the empty channel level",
        LaneActivity.Powered => "A drone is powered on (the floor is above the empty channel level) but isn't moving much",
        LaneActivity.Flying => "Best guess that a drone is flying nearby: RSSI is moving around a lot, or there was a pass recently",
        LaneActivity.Passing => "A drone is passing the gate: RSSI is above the entry level",
        _ => "",
    };

    public static string Icon(LaneActivity activity) => activity switch
    {
        LaneActivity.Empty => Icons.Material.Filled.SignalCellularOff,
        LaneActivity.Powered => Icons.Material.Filled.PowerSettingsNew,
        LaneActivity.Flying => Icons.Material.Filled.FlightTakeoff,
        LaneActivity.Passing => Icons.Material.Filled.Flag,
        _ => Icons.Material.Filled.QuestionMark,
    };

    public static Color Colour(LaneActivity activity) => activity switch
    {
        LaneActivity.Empty => Color.Default,
        LaneActivity.Powered => Color.Info,
        LaneActivity.Flying => Color.Warning,
        LaneActivity.Passing => Color.Success,
        _ => Color.Default,
    };

    public static string Name(LanePeakVerdict verdict) => verdict switch
    {
        LanePeakVerdict.Accepted => "Pass",
        LanePeakVerdict.TooSmall => "Too small",
        LanePeakVerdict.BelowTypical => "Below typical",
        LanePeakVerdict.TooLong => "Too long",
        _ => "Unknown",
    };

    public static string Description(LanePeakVerdict verdict) => verdict switch
    {
        LanePeakVerdict.Accepted => "Counted as a pass",
        LanePeakVerdict.TooSmall => "Not counted: lower than the minimum peak height above the floor",
        LanePeakVerdict.BelowTypical => "Not counted: much lower than recent passes (below the accept percentage)",
        LanePeakVerdict.TooLong => "Not counted: stayed above the entry level too long, something is sitting by the gate",
        _ => "",
    };
}
