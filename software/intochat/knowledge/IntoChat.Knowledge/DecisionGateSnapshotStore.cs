using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.AI.Decisions;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace IntoChat.Knowledge;

public sealed record PersistedDecisionOutcomeDto(
    string Action,
    double Score,
    float[] Vector,
    DateTimeOffset RecordedAt);

public sealed record PersistedDecisionHeadEntryDto(
    CompiledDecisionHeadDto Head,
    double[] CalScores,
    double[] CalLabels);

public sealed record DecisionGateBrainSnapshot(
    int GateVersion,
    Dictionary<string, PersistedDecisionHeadEntryDto> Heads,
    Dictionary<string, PersistedDecisionOutcomeDto[]> Outcomes,
    Dictionary<string, int> OutcomesSinceCompile,
    string[] InhibitedSkills);

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(DecisionGateBrainSnapshot))]
internal sealed partial class DecisionGateJsonContext : JsonSerializerContext;

public sealed class DecisionGateSnapshotStore
{
    private readonly string? _rootDirectory;

    [ActivatorUtilitiesConstructor]
    public DecisionGateSnapshotStore(IOptions<KnowledgeOptions>? options = null)
        : this(options?.Value.DecisionGateStoreDirectory)
    {
    }

    public DecisionGateSnapshotStore(string? rootDirectory)
    {
        if (!string.IsNullOrWhiteSpace(rootDirectory))
        {
            _rootDirectory = Path.GetFullPath(rootDirectory.Trim());
        }
    }

    public bool IsEnabled => _rootDirectory is not null;

    public static string ResolveSnapshotPath(string rootDirectory, BrainId brain)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(rootDirectory);
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(brain.Value)));
        return Path.Combine(Path.GetFullPath(rootDirectory.Trim()), $"{hash}.gate.json");
    }

    public DecisionGateBrainSnapshot? TryLoad(BrainId brain)
    {
        if (!IsEnabled)
        {
            return null;
        }

        var path = ResolveSnapshotPath(_rootDirectory!, brain);
        if (!File.Exists(path))
        {
            return null;
        }

        using var stream = File.OpenRead(path);
        return JsonSerializer.Deserialize(stream, DecisionGateJsonContext.Default.DecisionGateBrainSnapshot);
    }

    public async ValueTask SaveAsync(BrainId brain, DecisionGateBrainSnapshot snapshot, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (!IsEnabled)
        {
            return;
        }

        ct.ThrowIfCancellationRequested();
        Directory.CreateDirectory(_rootDirectory!);
        var targetPath = ResolveSnapshotPath(_rootDirectory!, brain);
        var tempPath = Path.Combine(_rootDirectory!, $"{Path.GetFileNameWithoutExtension(targetPath)}.{Guid.NewGuid():N}.tmp");
        try
        {
            await using (var stream = new FileStream(tempPath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 8192, useAsync: true))
            {
                await JsonSerializer.SerializeAsync(stream, snapshot, DecisionGateJsonContext.Default.DecisionGateBrainSnapshot, ct).ConfigureAwait(false);
                await stream.FlushAsync(ct).ConfigureAwait(false);
            }

            File.Move(tempPath, targetPath, overwrite: true);
        }
        catch
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { /* best-effort cleanup */ }
            }

            throw;
        }
    }
}
