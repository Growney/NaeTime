using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using NaeTime.Hardware.Abstractions;

namespace NaeTime.Hardware;

internal class RssiDistributionService : BackgroundService
{
    private readonly RssiChannel _rssiChannel;
    private readonly IEnumerable<IRssiConsumer> _rssiConsumers;
    private readonly ILogger<RssiDistributionService> _logger;

    public RssiDistributionService(RssiChannel rssiChannel, IEnumerable<IRssiConsumer> rssiConsumers, ILogger<RssiDistributionService> logger)
    {
        _rssiChannel = rssiChannel ?? throw new ArgumentNullException(nameof(rssiChannel));
        _rssiConsumers = rssiConsumers ?? throw new ArgumentNullException(nameof(rssiConsumers));
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
    }

    protected override Task ExecuteAsync(CancellationToken stoppingToken)
        => Task.WhenAll(DistributeRssiAsync(stoppingToken), DistributeDetectionAsync(stoppingToken));

    private async Task DistributeRssiAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            RssiValue rssiData = await _rssiChannel.ChannelQueue.WaitForDequeueAsync(stoppingToken);
            if (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            Distribute(consumer => consumer.HandleRssi(rssiData));
        }
    }

    private async Task DistributeDetectionAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            object? item = await _rssiChannel.DetectionQueue.WaitForDequeueAsync(stoppingToken);
            switch (item)
            {
                case LaneDetectionState state:
                    Distribute(consumer => consumer.HandleLaneDetection(state));
                    break;
                case LanePeak peak:
                    Distribute(consumer => consumer.HandleLanePeak(peak));
                    break;
            }
        }
    }

    private void Distribute(Action<IRssiConsumer> handle)
    {
        foreach (IRssiConsumer consumer in _rssiConsumers)
        {
            // Isolate consumers so one failing doesn't starve the others or stop the host
            try
            {
                handle(consumer);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "RSSI consumer {Consumer} failed", consumer.GetType().Name);
            }
        }
    }
}
