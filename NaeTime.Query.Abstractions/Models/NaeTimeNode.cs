namespace NaeTime.Query.Abstractions.Models;
public record NaeTimeNode(Guid Id, string Name, NaeTimeNodeLane[] Lanes)
{
    /// <summary>
    /// Attenuation of every lane's RSSI ADC: 0 = 0dB, 1 = 2.5dB, 2 = 6dB, 3 = 11dB.
    /// </summary>
    public RequestableValue<byte?> AdcAttenuation { get; init; } = new(null, null, false);
}
