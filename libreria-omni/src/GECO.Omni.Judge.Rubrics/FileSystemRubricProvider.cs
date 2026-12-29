using System.Collections.Concurrent;
using System.Text.Json;
using System.Text.Json.Serialization;
using GECO.Omni.Judge;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.FileProviders.Physical;
using Microsoft.Extensions.Options;

namespace GECO.Omni.Judge.Rubrics;

/// <summary>
/// Carica rubriche da file JSON con layout <c>{Path}/{rubricId}/{version}.json</c>. Cache
/// in-memory invalidata sui cambi del filesystem (<see cref="PhysicalFileProvider.Watch"/>,
/// stesso meccanismo di <c>IOptionsMonitor</c>). <see cref="GetAsync"/> senza versione risolve
/// il semver più alto disponibile per quel <c>rubricId</c>.
/// </summary>
public sealed class FileSystemRubricProvider : IRubricProvider, IDisposable
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true,
        Converters = { new JsonStringEnumConverter() },
    };

    private readonly string _rootPath;
    private readonly PhysicalFileProvider _fileProvider;
    private readonly ConcurrentDictionary<(string RubricId, string Version), Rubric> _cache = new();
    private IDisposable? _changeSubscription;

    /// <summary>Crea il provider risolvendo la directory radice da <paramref name="options"/>.</summary>
    public FileSystemRubricProvider(IOptions<FileSystemRubricsOptions> options)
    {
        _rootPath = ResolveRoot(options.Value.Path);
        Directory.CreateDirectory(_rootPath);
        _fileProvider = new PhysicalFileProvider(_rootPath);
        ArmChangeWatch();
    }

    /// <inheritdoc/>
    public async Task<Rubric?> GetAsync(string rubricId, string? version = null, CancellationToken ct = default)
    {
        var resolvedVersion = version ?? ResolveLatestVersion(rubricId);
        if (resolvedVersion is null)
            return null;

        if (_cache.TryGetValue((rubricId, resolvedVersion), out var cached))
            return cached;

        var filePath = Path.Combine(_rootPath, rubricId, $"{resolvedVersion}.json");
        if (!File.Exists(filePath))
            return null;

        var rubric = await LoadAndValidateAsync(filePath, ct);
        _cache[(rubricId, resolvedVersion)] = rubric;
        return rubric;
    }

    /// <inheritdoc/>
    public async Task<IReadOnlyList<RubricSummary>> ListAsync(CancellationToken ct = default)
    {
        var summaries = new List<RubricSummary>();
        if (!Directory.Exists(_rootPath))
            return summaries;

        foreach (var rubricDir in Directory.EnumerateDirectories(_rootPath))
        {
            var rubricId = Path.GetFileName(rubricDir);
            var latestVersion = ResolveLatestVersion(rubricId);
            if (latestVersion is null)
                continue;

            var rubric = await GetAsync(rubricId, latestVersion, ct);
            if (rubric is not null)
                summaries.Add(new RubricSummary(rubric.RubricId, rubric.Version, rubric.Title));
        }

        return summaries;
    }

    private async Task<Rubric> LoadAndValidateAsync(string filePath, CancellationToken ct)
    {
        var json = await File.ReadAllTextAsync(filePath, ct);

        Rubric? rubric;
        try
        {
            rubric = JsonSerializer.Deserialize<Rubric>(json, JsonOptions);
        }
        catch (JsonException ex)
        {
            throw new RubricValidationException([$"JSON non valido in '{filePath}': {ex.Message}"]);
        }

        if (rubric is null)
            throw new RubricValidationException([$"Il file '{filePath}' si è deserializzato a null."]);

        RubricValidator.Validate(rubric);
        return rubric;
    }

    private string? ResolveLatestVersion(string rubricId)
    {
        var dir = Path.Combine(_rootPath, rubricId);
        if (!Directory.Exists(dir))
            return null;

        string? best = null;
        Version? bestVersion = null;

        foreach (var file in Directory.EnumerateFiles(dir, "*.json"))
        {
            var name = Path.GetFileNameWithoutExtension(file);
            if (!Version.TryParse(name, out var parsed))
                continue;

            if (bestVersion is null || parsed > bestVersion)
            {
                bestVersion = parsed;
                best = name;
            }
        }

        return best;
    }

    private void ArmChangeWatch()
    {
        var token = _fileProvider.Watch("**/*.json");
        _changeSubscription = token.RegisterChangeCallback(OnRubricsChanged, null);
    }

    private void OnRubricsChanged(object? state)
    {
        _cache.Clear();
        ArmChangeWatch(); // il token di Watch è one-shot: va ri-armato dopo ogni notifica.
    }

    private static string ResolveRoot(string configuredPath) =>
        Path.IsPathRooted(configuredPath)
            ? configuredPath
            : Path.Combine(Directory.GetCurrentDirectory(), configuredPath);

    /// <inheritdoc/>
    public void Dispose()
    {
        _changeSubscription?.Dispose();
        _fileProvider.Dispose();
    }
}
