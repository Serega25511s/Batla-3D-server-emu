using System.Diagnostics;
using System.Net;
using Batla.Server.Api;
using Batla.Server.Contracts;
using Batla.Server.Networking;
using Batla.Server.Services;
using Batla.Server.Models;

namespace Batla.Server;

public static class BatlaApplication
{
    public static WebApplication Build(
        string[] args,
        Action<WebApplicationBuilder>? configureBuilder = null)
    {
        var builder = WebApplication.CreateBuilder(args);
        configureBuilder?.Invoke(builder);
        builder.Logging.AddFilter(
            "Microsoft.AspNetCore.Hosting.Diagnostics",
            LogLevel.Warning);

        var options = builder.Configuration
            .GetSection(BatlaServerOptions.SectionName)
            .Get<BatlaServerOptions>() ?? new BatlaServerOptions();

        options.Validate();

        var deviceOverrides = new Dictionary<int, RobotDeviceStatOverride>();
        foreach (var pair in options.Gameplay.DeviceStats)
        {
            if (!int.TryParse(
                    pair.Key,
                    System.Globalization.NumberStyles.Integer,
                    System.Globalization.CultureInfo.InvariantCulture,
                    out var deviceId) ||
                pair.Value is null)
            {
                throw new InvalidOperationException(
                    "BatlaServer:Gameplay:DeviceStats keys must be numeric " +
                    $"device ids; '{pair.Key}' is not one.");
            }

            deviceOverrides[deviceId] = pair.Value;
        }

        RobotDeviceStats.UseOverrides(deviceOverrides);

        var configuredUrls =
            builder.Configuration["urls"] ??
            Environment.GetEnvironmentVariable("ASPNETCORE_URLS");
        if (string.IsNullOrWhiteSpace(configuredUrls))
        {
            var listenAddress = IPAddress.Parse(options.ListenAddress);
            builder.WebHost.UseUrls(
                new UriBuilder(
                    Uri.UriSchemeHttp,
                    listenAddress.ToString(),
                    options.HttpPort).Uri.GetLeftPart(UriPartial.Authority));
        }
        else if (string.Equals(
                     options.Authentication.Mode,
                     "Development",
                     StringComparison.Ordinal))
        {
            EnsureLoopbackUrls(configuredUrls);
        }

        builder.Services.AddSingleton(options);
        builder.Services.AddSingleton<IGameEndpointProvider, ConfiguredGameEndpointProvider>();
        builder.Services.AddSingleton<IShopCatalog, EmbeddedShopCatalog>();
        builder.Services.AddSingleton<IAccountRepository, SqliteAccountRepository>();
        builder.Services.AddSingleton<IRoomDirectory, InMemoryRoomDirectory>();
        builder.Services.AddSingleton<IAdmissionTokenService, AdmissionTokenService>();
        builder.Services.AddSingleton<SteamWebApiClient>();
        builder.Services.AddSingleton<SteamGameServerTicketValidator>();
        builder.Services.AddSingleton<ISteamGameServerTicketValidator>(
            services =>
                services.GetRequiredService<SteamGameServerTicketValidator>());
        builder.Services.AddHostedService(
            services =>
                services.GetRequiredService<SteamGameServerTicketValidator>());
        builder.Services.AddSingleton<ISteamTicketValidator, ConfiguredSteamTicketValidator>();
        builder.Services.AddSingleton<
            ISteamDlcOwnershipVerifier,
            ConfiguredSteamDlcOwnershipVerifier>();
        builder.Services.AddSingleton<IBatlaState, PersistentBatlaState>();
        if (options.EnableUdpServer)
        {
            builder.Services.AddHostedService<LidgrenGameServer>();
        }

        var app = builder.Build();

        app.Use(async (context, next) =>
        {
            var started = Stopwatch.GetTimestamp();
            await next(context);
            var elapsed = Stopwatch.GetElapsedTime(started);
            app.Logger.LogInformation(
                "{Method} {Path} -> {StatusCode} in {ElapsedMs:F1} ms",
                context.Request.Method,
                context.Request.Path,
                context.Response.StatusCode,
                elapsed.TotalMilliseconds);
        });

        app.MapBatlaApi();
        return app;
    }

    private static void EnsureLoopbackUrls(string configuredUrls)
    {
        foreach (var configuredUrl in configuredUrls.Split(
                     ';',
                     StringSplitOptions.RemoveEmptyEntries |
                     StringSplitOptions.TrimEntries))
        {
            if (!Uri.TryCreate(
                    configuredUrl,
                    UriKind.Absolute,
                    out var uri) ||
                !IPAddress.TryParse(uri.Host, out var address) ||
                !IPAddress.IsLoopback(address))
            {
                throw new InvalidOperationException(
                    "Development authentication may only use explicit loopback HTTP URLs.");
            }
        }
    }
}
