using System.Text.Json;
using IntoChat.Knowledge.Contracts;
using IntoChat.Modules.AI.Resonance;
using IntoChat.Software;

namespace IntoChat.Knowledge;

/// <summary>
/// Loads <see cref="SoftwareManifest.Knowledge"/> pack declarations into <see cref="KnowledgeArenaHost"/>.
/// </summary>
public sealed class ManifestKnowledgeLoader(KnowledgeArenaHost arenaHost)
{
    public async Task<int> LoadFromManifestAsync(
        BrainId brain,
        SoftwareManifest manifest,
        Func<string, CancellationToken, ValueTask<string?>> readPackJson,
        CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(readPackJson);

        if (manifest.Knowledge is not { Count: > 0 })
        {
            return 0;
        }

        var totalImported = 0;
        foreach (var entry in manifest.Knowledge)
        {
            if (string.IsNullOrWhiteSpace(entry))
            {
                continue;
            }

            var json = await readPackJson(entry, ct).ConfigureAwait(false);
            if (string.IsNullOrWhiteSpace(json))
            {
                continue;
            }

            var pack = JsonSerializer.Deserialize(json, KnowledgeContractsJsonContext.Default.PortableKnowledgeGraph);
            if (pack is null)
            {
                continue;
            }

            totalImported += await arenaHost.ImportPackAsync(brain, pack, ct).ConfigureAwait(false);
        }

        return totalImported;
    }
}
