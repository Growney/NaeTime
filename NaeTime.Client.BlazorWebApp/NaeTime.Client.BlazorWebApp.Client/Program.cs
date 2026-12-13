using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.WebAssembly.Hosting;
using MudBlazor;
using MudBlazor.Services;
using NaeTime.Client.BlazorWebApp.Client.Services;
using NaeTime.Events.Integration.Channel;
using Toolbelt.Blazor.Extensions.DependencyInjection;

var builder = WebAssemblyHostBuilder.CreateDefault(args);

builder.Services.AddHttpClient(string.Empty, x =>
{
    x.BaseAddress = new Uri(builder.HostEnvironment.BaseAddress);
});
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
builder.Services.AddApiClients();
builder.Services.AddActiveSessionLinks();
builder.Services.AddSingleton<RssiService>(x=>
{
    NavigationManager navigationManager = x.GetRequiredService<NavigationManager>();
    string baseAddress = navigationManager.BaseUri.TrimEnd('/');
    return new RssiService(baseAddress);
});
builder.Services.AddEventChannel();
builder.Services.AddSingleton<IntegrationEventClient>(x =>
{
    NavigationManager navigationManager = x.GetRequiredService<NavigationManager>();
    string baseAddress = navigationManager.BaseUri.TrimEnd('/');
    return new IntegrationEventClient(baseAddress, x.GetRequiredService<EventChannel>());
});
builder.Services.AddSingleton<TimingService>();
builder.Services.AddScoped<NaeTime.Statistics.Pages.IOpenPracticeResultsSource, ClientOpenPracticeResultsSource>();

WebAssemblyHost host = builder.Build();

IntegrationEventClient integrationEventClient = host.Services.GetRequiredService<IntegrationEventClient>();
// Created up front so it's listening before any events arrive, and starts loading the active session's timing straight away.
host.Services.GetRequiredService<TimingService>();
_ = integrationEventClient.StartAsync();

await host.RunAsync();
