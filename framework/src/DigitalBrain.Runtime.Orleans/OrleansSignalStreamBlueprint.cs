using DigitalBrain.Streams;
using DigitalBrain.Synapses;

namespace DigitalBrain.Runtime.Orleans;

public interface IBrainTopologyGrain : IGrainWithStringKey
{
    Task MountKnowledgePackAsync(KnowledgePack pack, AuthorityRing ring);

    Task UnmountKnowledgePackAsync(KnowledgePackId packId);

    Task<KnowledgePack> ExportKnowledgePackAsync(KnowledgeExportQuery? query);

    Task RecordVerificationOutcomeAsync(CausalTraceId traceId, OutcomeValence outcome);
}

public static class OrleansSignalStreamRoutingPolicy
{
    public const string PersistentStreamProviderName = "DigitalBrainPersistentStreams";
    public const string EphemeralBroadcastProviderName = "DigitalBrainEphemeralBroadcast";

    public static (string ProviderName, string StreamNamespace, string StreamKey) ResolveRoute(
        SignalStreamTopic topic,
        bool isEphemeralSignal)
    {
        var provider = isEphemeralSignal ? EphemeralBroadcastProviderName : PersistentStreamProviderName;
        var streamNamespace = $"digitalbrain.signals.{topic.SignalType.Value}";
        return (provider, streamNamespace, topic.Brain.Value);
    }
}

public static class PostgresBrainPersistenceSchema
{
    public const string FourTableAppendOnlyDdl = """
        CREATE TABLE IF NOT EXISTS brain_neuron_states (
            neuron_id         TEXT PRIMARY KEY,
            brain_id          TEXT NOT NULL,
            state_json        JSONB NOT NULL,
            concurrency_token TEXT NOT NULL,
            updated_at_utc    TIMESTAMPTZ NOT NULL DEFAULT NOW()
        );

        CREATE TABLE IF NOT EXISTS brain_signal_wal (
            brain_id        TEXT NOT NULL,
            cursor_sequence BIGINT NOT NULL,
            signal_id       TEXT NOT NULL,
            causal_trace_id TEXT NOT NULL,
            signal_type_id  TEXT NOT NULL,
            publisher_id    TEXT NOT NULL,
            authority_ring  SMALLINT NOT NULL,
            outcome_valence REAL NOT NULL,
            envelope_json   JSONB NOT NULL,
            created_at_utc  TIMESTAMPTZ NOT NULL DEFAULT NOW(),
            PRIMARY KEY (brain_id, cursor_sequence)
        );

        CREATE INDEX IF NOT EXISTS ix_brain_signal_wal_topic
            ON brain_signal_wal (brain_id, signal_type_id, cursor_sequence);

        CREATE TABLE IF NOT EXISTS brain_synapse_topology (
            brain_id          TEXT NOT NULL,
            synapse_id        TEXT NOT NULL,
            knowledge_pack_id TEXT NULL,
            authority_ring    SMALLINT NOT NULL,
            base_weight       REAL NOT NULL,
            learned_delta     REAL NOT NULL,
            descriptor_json   JSONB NOT NULL,
            updated_at_utc    TIMESTAMPTZ NOT NULL DEFAULT NOW(),
            PRIMARY KEY (brain_id, synapse_id)
        );

        CREATE TABLE IF NOT EXISTS brain_stream_cursors (
            subscription_id TEXT PRIMARY KEY,
            brain_id        TEXT NOT NULL,
            topic_key       TEXT NOT NULL,
            cursor_sequence BIGINT NOT NULL,
            updated_at_utc  TIMESTAMPTZ NOT NULL DEFAULT NOW()
        );
        """;
}
