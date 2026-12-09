namespace NaeTime.Hardware.Abstractions;

public interface IRssiConsumer
{
    void HandleRssi(RssiValue value);

    void HandleLaneDetection(LaneDetectionState state)
    {
    }

    void HandleLanePeak(LanePeak peak)
    {
    }
}
