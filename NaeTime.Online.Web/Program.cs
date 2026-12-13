using MudBlazor.Services;
using NaeTime.Online.Web.Api;
using NaeTime.Online.Web.Components;
using NaeTime.Online.Web.Domain;
using NaeTime.Online.Web.Identity;
using NaeTime.Online.Web.Services;
using NaeTime.Statistics.Pages;

WebApplicationBuilder builder = WebApplication.CreateBuilder(args);

builder.Services.AddOnlineIdentity(builder.Configuration, builder.Environment);
builder.Services.AddOnlineApi();
// Devices gzip their uploads, as a pilot's timing grows large through a session.
builder.Services.AddRequestDecompression();
// The account pages are ASP.NET Core Identity's Razor Pages; everything else is Blazor.
builder.Services.AddRazorPages();
builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddCascadingAuthenticationState();
builder.Services.AddMudServices();

// Clubs, sessions and the timing synced from NaeTime clients are event sourced, as they are on the client.
builder.Services.AddSQLiteEventDbLite();
builder.Services.AddSingletonLiveProjection<ClubDirectoryProjection>();
builder.Services.AddSingletonLiveProjection<LinkedTimingProjection>();
builder.Services.AddSingletonLiveProjection<PilotDirectoryProjection>();
builder.Services.AddTransient<ClubService>();
builder.Services.AddTransient<PilotService>();
builder.Services.AddSingleton<LinkedTimingSyncService>();
builder.Services.AddScoped<OnlineOpenPracticeResultsSource>();
builder.Services.AddScoped<IOpenPracticeResultsSource>(x => x.GetRequiredService<OnlineOpenPracticeResultsSource>());

WebApplication app = builder.Build();

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseRequestDecompression();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorPages().WithStaticAssets();
app.MapOnlineTokenEndpoint();
app.MapVerificationDecision();
app.MapOnlineApi();
app.MapRazorComponents<App>()
    .AddInteractiveServerRenderMode();

app.Run();
