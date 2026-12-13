
using NaeTime.Client.BlazorWebApp.Endpoints;

namespace Microsoft.AspNetCore.Builder;

public static class Endpoints
{
    public static WebApplication MapNaeTimeEndPoints(this WebApplication application)
    {
        application.MapHardwareQueryHandlerEndpoints();
        application.MapImmersionRCCommandHandlerEndpoints();
        application.MapNaeTimeNodeCommandHandlerEndpoints();
        application.MapFPVGateCommandHandlerEndpoints();
        application.MapOpenPracticeCommandHandlerEndpoints();
        application.MapTimingQueryHandlerEndpoints();
        application.MapPilotCommandHandlerEndpoints();
        application.MapPilotQueryHandlerEndpoints();
        application.MapSessionsCommandHandlerEndpoints();
        application.MapSessionQueryHandlerEndpoints();
        application.MapTrackCommandHandlerEndpoints();
        application.MapTrackQueryHandlerEndpoints();
        application.MapELRSBackpackInterfaceCommandHandlerEndpoints();
        application.MapDetectionCommandHandlerEndpoints();
        application.MapRssiEndpoints();
        application.MapClockSyncEndpoints();
        application.MapTuningCommandHandlerEndpoints();
        application.MapTuningQueryHandlerEndpoints();
        application.MapOnlineEndpoints();

        return application;
    }
}
