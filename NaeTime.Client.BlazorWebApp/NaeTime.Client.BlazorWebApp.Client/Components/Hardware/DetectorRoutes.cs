using NaeTime.Query.Abstractions.Models;

namespace NaeTime.Client.BlazorWebApp.Client.Components.Hardware;

public static class DetectorRoutes
{
    /// <summary>The page a detector is edited on.</summary>
    public static string EditUrl(Guid id, DetectorType type) => type switch
    {
        DetectorType.EthernetLapRF8Channel => $"/hardware/immersionrclaprf/ethernet8/{id}",
        DetectorType.NaeTimeSerial => $"/hardware/naetimeserial/{id}",
        DetectorType.NaeTimeEthernet => $"/hardware/naetimenode/network/{id}",
        DetectorType.FPVGateNetwork => $"/hardware/fpvgate/network/{id}",
        _ => throw new NotSupportedException($"Detector type {type} is not supported."),
    };
}
