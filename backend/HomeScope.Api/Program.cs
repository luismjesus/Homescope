using HomeScope.Api.Options;
using HomeScope.Api.Services;

var builder = WebApplication.CreateBuilder(args);
builder.Configuration
    .AddJsonFile("appsettings.Local.json", optional: true, reloadOnChange: true)
    .AddEnvironmentVariables();

if (args.Length > 0)
{
    builder.Configuration.AddCommandLine(args);
}

builder.Services
    .AddOptions<MetricsOptions>()
    .Bind(builder.Configuration.GetSection(MetricsOptions.SectionName))
    .Validate(options => options.CollectionIntervalSeconds is >= 2 and <= 300
            && !string.IsNullOrWhiteSpace(options.ProcPath)
            && !string.IsNullOrWhiteSpace(options.SysPath),
        "A configuração da recolha de métricas é inválida.")
    .ValidateOnStart();

builder.Services
    .AddOptions<DashboardCorsOptions>()
    .Bind(builder.Configuration.GetSection(DashboardCorsOptions.SectionName));

builder.Services
    .AddOptions<ServiceMonitoringOptions>()
    .Bind(builder.Configuration.GetSection(ServiceMonitoringOptions.SectionName))
    .Validate(ServiceMonitoringOptions.IsValid, "A configuração da monitorização de serviços é inválida.")
    .ValidateOnStart();

builder.Services
    .AddOptions<HistoryOptions>()
    .Bind(builder.Configuration.GetSection(HistoryOptions.SectionName))
    .Validate(HistoryOptions.IsValid, "A configuração do histórico é inválida.")
    .ValidateOnStart();

var allowedOrigins = builder.Configuration
    .GetSection($"{DashboardCorsOptions.SectionName}:AllowedOrigins")
    .Get<string[]>() ?? [];

builder.Services.AddCors(options =>
{
    options.AddPolicy("Dashboard", policy =>
    {
        if (allowedOrigins.Length > 0)
        {
            policy.WithOrigins(allowedOrigins)
                .AllowAnyHeader()
                .AllowAnyMethod();
        }
    });
});

builder.Services.AddSingleton<SystemMetricsCache>();
builder.Services.AddSingleton<ISystemMetricsCollector, SystemMetricsCollector>();
builder.Services.AddHostedService<SystemMetricsBackgroundService>();
builder.Services.AddSingleton<HistoryEventStore>();
builder.Services.AddSingleton<HistoryPostgresRepository>();
builder.Services.AddHostedService<HistoryPersistenceBackgroundService>();
builder.Services.AddHttpClient("ServiceMonitor", client =>
{
    client.DefaultRequestHeaders.UserAgent.ParseAdd("HomeScope/0.2");
});
builder.Services.AddHttpClient("ServiceDiscovery", client =>
{
    client.DefaultRequestHeaders.UserAgent.ParseAdd("HomeScope-Discovery/0.2");
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
{
    AllowAutoRedirect = false,
    UseProxy = false,
});
builder.Services.AddHttpClient("DeviceDescription", client =>
{
    client.DefaultRequestHeaders.UserAgent.ParseAdd("HomeScope-Discovery/0.3");
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
{
    AllowAutoRedirect = false,
    UseProxy = false,
});
builder.Services.AddSingleton<ServiceAliasStore>();
builder.Services.AddSingleton<DeviceAliasStore>();
builder.Services.AddSingleton<MdnsNameResolver>();
builder.Services.AddSingleton<IMdnsNameResolver>(services => services.GetRequiredService<MdnsNameResolver>());
builder.Services.AddHostedService(services => services.GetRequiredService<MdnsNameResolver>());
builder.Services.AddSingleton<SsdpNameResolver>();
builder.Services.AddSingleton<ISsdpNameResolver>(services => services.GetRequiredService<SsdpNameResolver>());
builder.Services.AddHostedService(services => services.GetRequiredService<SsdpNameResolver>());
builder.Services.AddSingleton<INetBiosNameResolver, NetBiosNameResolver>();
builder.Services.AddSingleton<INetworkDiscovery, NetworkDiscovery>();
builder.Services.AddHostedService<NetworkDiscoveryBackgroundService>();
builder.Services.AddSingleton<IServiceDiscovery, LocalServiceDiscovery>();
builder.Services.AddSingleton<ServiceMonitorCache>();
builder.Services.AddSingleton<IServiceMonitor, ServiceMonitor>();
builder.Services.AddHostedService<ServiceMonitoringBackgroundService>();

var app = builder.Build();

app.UseCors("Dashboard");

app.MapGet("/health", () => Results.Ok(new
{
    status = "healthy",
    service = "HomeScope.Api",
    checkedAtUtc = DateTimeOffset.UtcNow,
}));

app.MapGet("/api/v1/system/metrics", (HttpContext context, SystemMetricsCache cache) =>
{
    context.Response.Headers.CacheControl = "no-store";
    var snapshot = cache.Current;
    return snapshot is null
        ? Results.StatusCode(StatusCodes.Status503ServiceUnavailable)
        : Results.Ok(snapshot);
});

app.MapGet("/api/v1/services", (HttpContext context, ServiceMonitorCache cache) =>
{
    context.Response.Headers.CacheControl = "no-store";
    var snapshot = cache.Current;
    return snapshot is null
        ? Results.StatusCode(StatusCodes.Status503ServiceUnavailable)
        : Results.Ok(snapshot);
});

app.MapGet("/api/v1/network/devices", (HttpContext context, INetworkDiscovery discovery) =>
{
    context.Response.Headers.CacheControl = "no-store";
    var snapshot = discovery.CurrentDevices;
    return snapshot is null
        ? Results.StatusCode(StatusCodes.Status503ServiceUnavailable)
        : Results.Ok(snapshot);
});

app.MapGet("/api/v1/history", (HttpContext context, HistoryEventStore history, int? limit) =>
{
    context.Response.Headers.CacheControl = "no-store";
    var safeLimit = Math.Clamp(limit ?? 100, 1, 500);
    return Results.Ok(history.GetSnapshot(safeLimit));
});

app.MapPut("/api/v1/services/{id}/alias", async (
    string id,
    AliasRequest request,
    ServiceAliasStore aliases,
    ServiceMonitorCache cache,
    CancellationToken cancellationToken) =>
{
    var name = request.Name.Trim();
    if (string.IsNullOrWhiteSpace(id) || id.Length > 160 || string.IsNullOrWhiteSpace(name) || name.Length > 80)
    {
        return Results.BadRequest(new { error = "O identificador ou nome do serviço é inválido." });
    }

    await aliases.SetAsync(id, name, cancellationToken);
    cache.Rename(id, name);
    return Results.NoContent();
});

app.MapDelete("/api/v1/services/{id}/alias", async (
    string id,
    ServiceAliasStore aliases,
    CancellationToken cancellationToken) =>
{
    await aliases.RemoveAsync(id, cancellationToken);
    return Results.NoContent();
});

app.MapPut("/api/v1/network/devices/{id}/alias", async (
    string id,
    AliasRequest request,
    DeviceAliasStore aliases,
    INetworkDiscovery discovery,
    CancellationToken cancellationToken) =>
{
    var name = request.Name.Trim();
    if (string.IsNullOrWhiteSpace(id) || id.Length > 160 || string.IsNullOrWhiteSpace(name) || name.Length > 80)
    {
        return Results.BadRequest(new { error = "O identificador ou nome do dispositivo é inválido." });
    }

    await aliases.SetAsync(id, name, cancellationToken);
    discovery.RenameDevice(id, name);
    return Results.NoContent();
});

app.Run();

public sealed record AliasRequest(string Name);
