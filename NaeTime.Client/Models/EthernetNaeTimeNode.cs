namespace NaeTime.Client.Models;
public class EthernetNaeTimeNode : NaeTimeNode
{
    /// <summary>
    /// IP address or domain name of the node.
    /// </summary>
    public string? Host { get; set; }
    public ushort Port { get; set; }

    /// <summary>
    /// Requested attenuation of the RSSI ADCs (0 = 0dB, 1 = 2.5dB, 2 = 6dB, 3 = 11dB), null if never set.
    /// </summary>
    public byte? AdcAttenuation { get; set; }
    /// <summary>
    /// Attenuation the node last reported, null if unknown.
    /// </summary>
    public byte? ConfirmedAdcAttenuation { get; set; }
}
