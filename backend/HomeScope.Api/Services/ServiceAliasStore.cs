using System.Text.Json;
using HomeScope.Api.Options;
using Microsoft.Extensions.Options;

namespace HomeScope.Api.Services;

public sealed class ServiceAliasStore
{
    private static readonly JsonSerializerOptions JsonOptions = new() { WriteIndented = true };
    private readonly SemaphoreSlim _writeLock = new(1, 1);
    private readonly object _sync = new();
    private readonly string _filePath;
    private Dictionary<string, string> _aliases;

    public ServiceAliasStore(
        IHostEnvironment environment,
        IOptions<ServiceMonitoringOptions> options,
        ILogger<ServiceAliasStore> logger)
    {
        _filePath = Path.IsPathRooted(options.Value.AliasesFilePath)
            ? options.Value.AliasesFilePath
            : Path.Combine(environment.ContentRootPath, options.Value.AliasesFilePath);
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

    public async Task RemoveAsync(string id, CancellationToken cancellationToken)
    {
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            lock (_sync)
            {
                _aliases.Remove(id);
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
            logger.LogWarning(exception, "Não foi possível ler os nomes personalizados dos serviços.");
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
