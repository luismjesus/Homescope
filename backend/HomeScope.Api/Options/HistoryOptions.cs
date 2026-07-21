namespace HomeScope.Api.Options;

public sealed class HistoryOptions
{
    public const string SectionName = "HomeScope:History";

    public int MaxInMemoryEvents { get; init; } = 500;

    public int RetentionDays { get; init; } = 30;

    public int DatabaseRetrySeconds { get; init; } = 30;

    public bool DatabaseEnabled { get; init; }

    public static bool IsValid(HistoryOptions options) =>
        options.MaxInMemoryEvents is >= 50 and <= 10_000
        && options.RetentionDays is >= 1 and <= 3_650
        && options.DatabaseRetrySeconds is >= 5 and <= 300;
}
