namespace HomeScope.Api.Options;

public sealed class DashboardCorsOptions
{
    public const string SectionName = "HomeScope:Cors";

    public string[] AllowedOrigins { get; init; } = [];
}
