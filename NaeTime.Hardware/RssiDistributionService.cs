using System;
using System.Collections.Generic;
using System.Text;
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

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while(!stoppingToken.IsCancellationRequested)
        {
            var rssiData = await _rssiChannel.ChannelQueue.WaitForDequeueAsync(stoppingToken);
            foreach (var consumer in _rssiConsumers)
            {
                // Isolate consumers so one failing doesn't starve the others or stop the host
                try
                {
                    consumer.HandleRssi(rssiData);
                }
                catch (Exception ex)
                {
                    _logger.LogError(ex, "RSSI consumer {Consumer} failed", consumer.GetType().Name);
                }
            }
        }
    }
}
