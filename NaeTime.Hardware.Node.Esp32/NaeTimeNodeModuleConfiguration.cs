namespace NaeTime.Hardware.Node.Esp32;

/// <summary>
/// How the node's RX5808 modules are shared between lanes.
/// </summary>
/// <param name="LaneCount">Number of lanes the node has (lanes 0 to LaneCount - 1).</param>
/// <param name="LanesPerModule">Lanes served by each module socket; 0 means no module is fitted. A module with several lanes is retuned between them.</param>
public record NaeTimeNodeModuleConfiguration(byte LaneCount, byte[] LanesPerModule);
