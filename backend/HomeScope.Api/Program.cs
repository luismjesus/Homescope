using HomeScope.Api.Options;
using HomeScope.Api.Services;

var builder = WebApplication.CreateBuilder(args);

builder.Services
    .AddOptions<MetricsOptions>()
    .Bind(builder.Configuration.GetSection(MetricsOptions.SectionName))
    .Validate(options => options.CollectionIntervalSeconds is >= 2 and <= 300,
        "O intervalo de recolha deve estar entre 2 e 300 segundos.")
    .ValidateOnStart();

builder.Services
    .AddOptions<DashboardCorsOptions>()
    .Bind(builder.Configuration.GetSection(DashboardCorsOptions.SectionName));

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

app.Run();
