using MudBlazor;
using MudBlazor.Services;
using NaeTime.Client.BlazorWebApp.Components;
using NaeTime.Client.BlazorWebApp.Hubs;
using NaeTime.Client.BlazorWebApp.Services;
using NaeTime.Hardware.Abstractions;
using Toolbelt.Blazor.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Builder;
using NaeTime.Client.BlazorWebApp;
using NaeTime.Client.BlazorWebApp.Rssi;
using NaeTime.Command.Abstractions;
using NaeTime.Query.Abstractions;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddMudServices(config =>
{
    config.SnackbarConfiguration.PositionClass = Defaults.Classes.Position.BottomLeft;

    config.SnackbarConfiguration.PreventDuplicates = false;
    config.SnackbarConfiguration.NewestOnTop = false;
    config.SnackbarConfiguration.ShowCloseIcon = true;
    config.SnackbarConfiguration.VisibleStateDuration = 5000;
    config.SnackbarConfiguration.HideTransitionDuration = 500;
    config.SnackbarConfiguration.ShowTransitionDuration = 500;
    config.SnackbarConfiguration.SnackbarVariant = Variant.Filled;
});
builder.Services.AddSpeechSynthesis();
// Add services to the container.
builder.Services.AddSQLiteEventDbLite();
builder.Services.AddSignalR();
builder.Services.AddHttpClient();
builder.Services.AddNaeTimeQueries();
builder.Services.AddNaeTimeCommand();
builder.Services.AddHardwareCore();
builder.Services.AddNaeTimeEventReactions();
builder.Services.AddImmersionRCHardware();
builder.Services.AddBackpack();
builder.Services.AddEsp32NodeTimers();
builder.Services.AddFPVGateHardware();

// Sends live RSSI to the browsers, in batches of what each has subscribed to (see RssiHub).
builder.Services.AddSingleton<RssiDistributionService>();
builder.Services.AddSingleton<IRssiConsumer>(x => x.GetRequiredService<RssiDistributionService>());
builder.Services.AddHostedService(x => x.GetRequiredService<RssiDistributionService>());

// Keeps the RSSI readings from the lanes in use (race lanes and a rolling open practice buffer) for review.
builder.Services.AddSingleton<RssiStore>();
builder.Services.AddSingleton<RssiRecorder>();
builder.Services.AddSingleton<IRssiConsumer>(x => x.GetRequiredService<RssiRecorder>());
builder.Services.AddHostedService(x => x.GetRequiredService<RssiRecorder>());
builder.Services.AddTransient<IRssiQueryHandler, RssiQueryHandler>();
builder.Services.AddTransient<IRssiCommandHandler, RssiCommandHandler>();
builder.Services.AddTransient<IClockSyncQueryHandler, ClockSyncQueryHandler>();

builder.Services.AddAnnouncer<ServerSpeech, ServerTonePlayer>();
builder.Services.AddHostedService<IntegrationEventDistributionService>();
// Signs the device in to NaeTime Online and syncs the timing of linked sessions there.
builder.Services.AddNaeTimeOnlineClient(builder.Configuration);

builder.Services.AddRazorComponents()
    .AddInteractiveWebAssemblyComponents();

builder.Services.AddCors(x =>
{
    x.AddDefaultPolicy(p =>
    {
        p.AllowAnyHeader();
        p.AllowAnyMethod();
        p.AllowAnyOrigin();
    });
});

WebApplication app = builder.Build();

app.UseCors();

// Configure the HTTP request pipeline.
if (app.Environment.IsDevelopment())
{
    app.UseWebAssemblyDebugging();
}
else
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
}
// Add COOP / COEP for multithreading
app.Use(async (context, next) =>
{
    context.Response.Headers["Cross-Origin-Opener-Policy"] = "same-origin";
    context.Response.Headers["Cross-Origin-Embedder-Policy"] = "require-corp";
    await next();
});

app.UseAntiforgery();

app.MapStaticAssets();
app.MapHub<RssiHub>("/rssiHub");
app.MapHub<IntegrationEventHub>("/integrationEventHub");

app.MapRazorComponents<App>()
    .AddInteractiveWebAssemblyRenderMode()
    .AddAdditionalAssemblies(typeof(NaeTime.Client.BlazorWebApp.Client._Imports).Assembly);
app.MapNaeTimeEndPoints();

app.Run();
