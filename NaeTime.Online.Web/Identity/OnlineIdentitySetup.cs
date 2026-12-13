using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Identity.UI.Services;
using Microsoft.EntityFrameworkCore;
using NaeTime.Online.Abstractions;
using NaeTime.Online.Web.Data;
using OpenIddict.Abstractions;
using System.Security.Claims;
using System.Security.Cryptography.X509Certificates;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace NaeTime.Online.Web.Identity;

public static class OnlineIdentitySetup
{
    /// <summary>
    /// Accounts (ASP.NET Core Identity with its default UI) and OpenIddict as the authorization server that NaeTime clients sign in to
    /// with the device authorization flow, plus validation of the access tokens they send to the API.
    /// </summary>
    public static IServiceCollection AddOnlineIdentity(this IServiceCollection services, IConfiguration configuration, IWebHostEnvironment environment)
    {
        services.AddDbContext<OnlineIdentityDbContext>(options =>
        {
            options.UseSqlite(configuration.GetConnectionString("Identity") ?? "Data Source=naetime-online-identity.db");
            options.UseOpenIddict();
        });

        IConfigurationSection emailSection = configuration.GetSection(OnlineEmailOptions.SectionName);
        OnlineEmailOptions email = emailSection.Get<OnlineEmailOptions>() ?? new OnlineEmailOptions();
        services.Configure<OnlineEmailOptions>(emailSection);

        services.AddDefaultIdentity<IdentityUser>(options =>
            {
                // Email addresses match users to their pilots on NaeTime clients, so they're confirmed before an account can be used.
                options.SignIn.RequireConfirmedAccount = email.RequireConfirmation;
                options.SignIn.RequireConfirmedEmail = email.RequireConfirmation;
                options.User.RequireUniqueEmail = true;
            })
            .AddEntityFrameworkStores<OnlineIdentityDbContext>();

        // Registered after the default UI's own sender, which does nothing, so this one is used.
        if (email.HasSmtp)
        {
            if (string.IsNullOrWhiteSpace(email.From))
            {
                throw new InvalidOperationException("Set Email:From to the address NaeTime Online's emails are sent from.");
            }
            services.AddSingleton<IEmailSender, SmtpEmailSender>();
        }
        else if (environment.IsDevelopment())
        {
            services.AddSingleton<IEmailSender, LoggingEmailSender>();
        }
        else if (email.RequireConfirmation)
        {
            throw new InvalidOperationException("Set Email:SmtpHost (and Email:From) so NaeTime Online can send the emails that confirm addresses, or set Email:RequireConfirmation to false.");
        }

        services.AddOpenIddict()
            .AddCore(options => options.UseEntityFrameworkCore().UseDbContext<OnlineIdentityDbContext>())
            .AddServer(options =>
            {
                options.SetDeviceAuthorizationEndpointUris(OnlineConstants.DeviceAuthorizationPath)
                       .SetEndUserVerificationEndpointUris(OnlineConstants.VerificationPath, VerificationEndpoint.DecisionPath.TrimStart('/'))
                       .SetTokenEndpointUris(OnlineConstants.TokenPath);

                options.AllowDeviceAuthorizationFlow()
                       .AllowRefreshTokenFlow();

                options.RegisterScopes(Scopes.OfflineAccess, Scopes.Profile, OnlineConstants.SyncScope);

                AddCredentials(options, configuration, environment);

                options.UseAspNetCore()
                       .EnableEndUserVerificationEndpointPassthrough()
                       .EnableTokenEndpointPassthrough();
            })
            .AddValidation(options =>
            {
                options.UseLocalServer();
                options.UseAspNetCore();
            });

        services.AddHostedService<OnlineIdentityInitialiser>();
        return services;
    }

    private static void AddCredentials(OpenIddictServerBuilder options, IConfiguration configuration, IWebHostEnvironment environment)
    {
        IConfigurationSection section = configuration.GetSection("OpenIddict");
        string? signingPath = section["SigningCertificatePath"];
        string? encryptionPath = section["EncryptionCertificatePath"];

        if (!string.IsNullOrWhiteSpace(signingPath) && !string.IsNullOrWhiteSpace(encryptionPath))
        {
            options.AddSigningCertificate(X509CertificateLoader.LoadPkcs12FromFile(signingPath, section["SigningCertificatePassword"]));
            options.AddEncryptionCertificate(X509CertificateLoader.LoadPkcs12FromFile(encryptionPath, section["EncryptionCertificatePassword"]));
            return;
        }
        if (!environment.IsDevelopment())
        {
            throw new InvalidOperationException("Set OpenIddict:SigningCertificatePath and OpenIddict:EncryptionCertificatePath to run NaeTime Online outside development.");
        }
        // Kept in the user's certificate store, so tokens survive restarts while developing.
        options.AddDevelopmentEncryptionCertificate()
               .AddDevelopmentSigningCertificate();
    }

    /// <summary>The claims put in a NaeTime client's tokens for a user, all of which go in the access token.</summary>
    public static ClaimsPrincipal CreatePrincipal(IdentityUser user, IEnumerable<string> scopes)
    {
        ClaimsIdentity identity = new(authenticationType: "OpenIddict", nameType: Claims.Name, roleType: Claims.Role);
        identity.SetClaim(Claims.Subject, user.Id)
                .SetClaim(Claims.Name, user.UserName)
                .SetClaim(Claims.Email, user.Email);
        identity.SetScopes(scopes);
        identity.SetDestinations(_ => [Destinations.AccessToken]);
        return new ClaimsPrincipal(identity);
    }
}

/// <summary>Creates the databases and registers the NaeTime client with OpenIddict when the site starts.</summary>
internal sealed class OnlineIdentityInitialiser(IServiceProvider serviceProvider) : IHostedService
{
    public async Task StartAsync(CancellationToken cancellationToken)
    {
        using IServiceScope scope = serviceProvider.CreateScope();

        OnlineIdentityDbContext context = scope.ServiceProvider.GetRequiredService<OnlineIdentityDbContext>();
        await context.Database.EnsureCreatedAsync(cancellationToken);

        IOpenIddictApplicationManager applications = scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>();
        OpenIddictApplicationDescriptor descriptor = new()
        {
            ClientId = OnlineConstants.ClientId,
            DisplayName = "NaeTime",
            ClientType = ClientTypes.Public,
            Permissions =
            {
                Permissions.Endpoints.DeviceAuthorization,
                Permissions.Endpoints.Token,
                Permissions.GrantTypes.DeviceCode,
                Permissions.GrantTypes.RefreshToken,
                Permissions.Scopes.Profile,
                Permissions.Prefixes.Scope + OnlineConstants.SyncScope,
            },
        };

        object? existing = await applications.FindByClientIdAsync(OnlineConstants.ClientId, cancellationToken);
        if (existing == null)
        {
            await applications.CreateAsync(descriptor, cancellationToken);
        }
        else
        {
            await applications.UpdateAsync(existing, descriptor, cancellationToken);
        }
    }

    public Task StopAsync(CancellationToken cancellationToken) => Task.CompletedTask;
}
