using Microsoft.AspNetCore.SignalR;
using NaeTime.Client.BlazorWebApp.Hubs;
using NaeTime.Hardware;
using NaeTime.Hardware.Abstractions;
using QueryModels = NaeTime.Query.Abstractions.Models;

namespace NaeTime.Client.BlazorWebApp.Services;

public class RssiDistributionService : IRssiConsumer
{
    private readonly IHubContext<RssiHub> _hubContext;

    public RssiDistributionService(IHubContext<RssiHub> hubContext)
    {
        _hubContext = hubContext;
    }

    public void HandleRssi(RssiValue value)
    {
        _hubContext.Clients.All.SendAsync("ReceiveRssi", new QueryModels.RssiValue(value.TimerId, value.Lane, value.Rssi, value.HardwareTime, value.ClockEpoch, value.UtcTime));
    }

    public void HandleLaneDetection(LaneDetectionState state)
        => _hubContext.Clients.All.SendAsync("ReceiveLaneDetection", ToQuery(state));

    public void HandleLanePeak(LanePeak peak)
        => _hubContext.Clients.All.SendAsync("ReceiveLanePeak", ToQuery(peak));

    public static QueryModels.LaneDetectionStatus ToQuery(LaneDetectionState state)
        => new(state.TimerId, state.Lane, (QueryModels.LaneActivity)state.Activity, state.IsLearning, state.IsManual, state.IsTesting,
            state.Empty, state.Floor, state.Noise, state.Movement, state.Typical, state.Entry, state.Exit, state.Peak, state.HardwareTime, state.ClockEpoch, state.UtcTime);

    public static QueryModels.LanePeakDetected ToQuery(LanePeak peak)
        => new(peak.TimerId, peak.Lane, (QueryModels.LanePeakVerdict)peak.Verdict, peak.PassUtcTime, peak.Duration, peak.Peak, peak.Floor, peak.Typical, peak.HardwareTime, peak.ClockEpoch);
}
