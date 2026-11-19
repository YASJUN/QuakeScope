using System.IO;
using System.Text.Json;
using System.Text.Json.Serialization;
using QuakeScope.Models;

namespace QuakeScope.Services;

public sealed class SnapshotCache
{
    private static readonly JsonSerializerOptions Options = new()
    {
        PropertyNameCaseInsensitive = true,
        WriteIndented = false,
        NumberHandling = JsonNumberHandling.AllowNamedFloatingPointLiterals
    };

    private readonly string _cachePath = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
        "QuakeScope", "snapshot.json");

    public async Task SaveAsync(CachedSnapshot snapshot, CancellationToken cancellationToken = default)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_cachePath)!);
            await using var stream = File.Create(_cachePath);
            await JsonSerializer.SerializeAsync(stream, snapshot, Options, cancellationToken);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // Cache persistence is optional; live data should still be shown on read-only systems.
        }
    }

    public async Task<CachedSnapshot?> LoadAsync(CancellationToken cancellationToken = default)
    {
        if (!File.Exists(_cachePath)) return null;
        try
        {
            await using var stream = File.OpenRead(_cachePath);
            return await JsonSerializer.DeserializeAsync<CachedSnapshot>(stream, Options, cancellationToken);
        }
        catch (Exception exception) when (exception is JsonException or IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }
}
