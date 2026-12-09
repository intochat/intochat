using DigitalBrain.Access;
using DigitalBrain.Neurons;
using IntoChat.OS.Modules.RelateDb;

namespace IntoChat.OS.Modules.AI.Memory;

[Neuron("ai.memory-writer")]
internal sealed class MemoryWriterNeuron(EdgeAuthority? edgeAuthority = null) : Neuron, IMemoryWriter
{
    private IDisposable? EnterModuleScope()
        => edgeAuthority?.Enter(edgeAuthority.Module(AIModule.ModuleName, Id.Brain));

    public async Task<int> Write(MemoryCollection collection, MemoryWriteNote[] notes, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentNullException.ThrowIfNull(notes);
        if (notes.Length is 0 or > 256)
        {
            throw new ArgumentOutOfRangeException(nameof(notes), "Write 1-256 notes per call.");
        }

        var documents = new MemoryDocument[notes.Length];
        for (var i = 0; i < notes.Length; i++)
        {
            documents[i] = ToDocument(notes[i]);
        }

        return await Brain.Get<IPersonalMemory>().Index(collection, documents, ct).ConfigureAwait(true);
    }

    public async Task<int> Link(MemoryEntity[] entities, MemoryLink[] links, CancellationToken ct = default)
    {
        RequireSameBrain();
        ArgumentNullException.ThrowIfNull(entities);
        ArgumentNullException.ThrowIfNull(links);
        if (entities.Length == 0 && links.Length == 0)
        {
            return 0;
        }
        if (entities.Length + links.Length > 512)
        {
            throw new ArgumentOutOfRangeException(nameof(entities), "Link at most 512 entities and relationships per call.");
        }

        using var scope = EnterModuleScope();
        IRelateGraph graph;
        try
        {
            graph = Brain.Get<IRelateGraph>();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            System.Diagnostics.Trace.TraceInformation($"ai.memory-writer graph link skipped: {ex.Message}");
            return 0;
        }

        var written = 0;
        foreach (var entity in entities)
        {
            Require(await graph.UpsertNodeAsync(
                entity.Kind, entity.KeyProperty, entity.KeyValue, entity.Properties, ct).ConfigureAwait(true),
                $"node {entity.Kind}");
            written++;
        }

        foreach (var link in links)
        {
            Require(await graph.UpsertRelationshipAsync(
                link.FromKind, link.FromKeyProperty, link.FromKeyValue,
                link.RelationType,
                link.ToKind, link.ToKeyProperty, link.ToKeyValue,
                ct: ct).ConfigureAwait(true),
                $"relationship {link.RelationType}");
            written++;
        }

        return written;
    }

    private static MemoryDocument ToDocument(MemoryWriteNote note) => new(
        note.Id,
        note.Kind,
        note.Title,
        note.Text,
        note.OccurredAt,
        RecordingFileId: Facet(note, MemoryFacets.RecordingFileId),
        MeetingEventRef: Facet(note, MemoryFacets.MeetingEventRef),
        Participants: Split(Facet(note, MemoryFacets.Participants)),
        Language: Facet(note, MemoryFacets.Language));

    private static string? Facet(MemoryWriteNote note, string key)
        => note.Facets is not null && note.Facets.TryGetValue(key, out var value) ? value : null;

    private static string[]? Split(string? value)
        => string.IsNullOrWhiteSpace(value)
            ? null
            : value.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static void Require(RelateQueryResult result, string what)
    {
        if (!result.Succeeded)
        {
            throw new InvalidOperationException($"Memory graph update failed for {what}: {result.Error}");
        }
    }
}
