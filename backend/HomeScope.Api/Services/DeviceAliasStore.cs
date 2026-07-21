using System.Text.Json;
using HomeScope.Api.Options;
using Microsoft.Extensions.Options;

namespace HomeScope.Api.Services;

public sealed class DeviceAliasStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly object _sync = new();
    private readonly string _filePath;
    private Dictionary<string, string> _aliases;

    public DeviceAliasStore(
        IHostEnvironment environment,
        IOptions<ServiceMonitoringOptions> options,
        ILogger<DeviceAliasStore> logger)
    {
        _filePath = Path.IsPathRooted(options.Value.DeviceAliasesFilePath)
            ? options.Value.DeviceAliasesFilePath
            : Path.Combine(environment.ContentRootPath, options.Value.DeviceAliasesFilePath);
        _aliases = Load(logger);
    }

    public string? Get(string id)
    {
        lock (_sync)
        {
            return _aliases.GetValueOrDefault(id);
        }
    }

    public async Task SetAsync(string id, string name, CancellationToken cancellationToken)
    {
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            lock (_sync)
            {
                _aliases[id] = name;
            }

            await SaveAsync(cancellationToken);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    private Dictionary<string, string> Load(ILogger logger)
    {
        try
        {
            if (!File.Exists(_filePath)) return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            var values = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(_filePath), JsonOptions) ?? [];
            return new Dictionary<string, string>(values, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            logger.LogWarning(exception, "Não foi possível ler os nomes personalizados dos dispositivos.");
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    private async Task SaveAsync(CancellationToken cancellationToken)
    {
        Dictionary<string, string> snapshot;
        lock (_sync)
        {
            snapshot = new Dictionary<string, string>(_aliases, StringComparer.OrdinalIgnoreCase);
        }

        var directory = Path.GetDirectoryName(_filePath);
        if (!string.IsNullOrWhiteSpace(directory)) Directory.CreateDirectory(directory);
        var temporaryPath = $"{_filePath}.tmp";
        await File.WriteAllTextAsync(temporaryPath, JsonSerializer.Serialize(snapshot, JsonOptions), cancellationToken);
        File.Move(temporaryPath, _filePath, overwrite: true);
    }
}
