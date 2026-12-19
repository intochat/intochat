using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text;
using DigitalBrain.Runtime.Orleans.Storage;
using Orleans;
using Orleans.Runtime;
using Orleans.Serialization;
using Orleans.Storage;

namespace DigitalBrain.Runtime.Orleans;

internal sealed class LocalFileGrainStorage : IGrainStorage
{
    private readonly string _directory;
    private readonly Serializer? _serializer;
    private readonly ConcurrentDictionary<string, Lock> _locks = new(StringComparer.Ordinal);

    public LocalFileGrainStorage(string directory, Serializer? serializer = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(directory);
        _directory = Path.GetFullPath(directory);
        _serializer = serializer;
    }

    public Task ReadStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        ArgumentNullException.ThrowIfNull(grainState);
        var key = $"{grainId}|{stateName}";
        lock (_locks.GetOrAdd(key, static _ => new Lock()))
        {
            var path = FilePath(key);
            if (!File.Exists(path))
            {
                grainState.State = CreateDefault<T>();
                grainState.ETag = null;
                grainState.RecordExists = false;
                return Task.CompletedTask;
            }

            var envelope = (DigitalBrain.Invocation.RuntimeProtocol.Deserialize(File.ReadAllBytes(path), typeof(StoredGrainEnvelope)) as StoredGrainEnvelope)
                ?? throw new IOException($"Corrupt grain state file '{path}'.");
            grainState.State = Decode<T>(envelope.Format, envelope.Payload);
            grainState.ETag = envelope.ETag;
            grainState.RecordExists = true;
            return Task.CompletedTask;
        }
    }

    public Task WriteStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        ArgumentNullException.ThrowIfNull(grainState);
        var key = $"{grainId}|{stateName}";
        lock (_locks.GetOrAdd(key, static _ => new Lock()))
        {
            var path = FilePath(key);
            ValidateWriteETag(path, grainState.ETag);
            var (format, payload) = Encode(grainState.State);
            var nextEtag = Guid.NewGuid().ToString("N");
            var envelope = new StoredGrainEnvelope(grainId.ToString(), stateName, nextEtag, format, payload);
            var serialized = DigitalBrain.Invocation.RuntimeProtocol.SerializeToUtf8Bytes(envelope, typeof(StoredGrainEnvelope));
            AtomicFileStore.WriteBytes(path, serialized);
            grainState.ETag = nextEtag;
            grainState.RecordExists = true;
            return Task.CompletedTask;
        }
    }

    public Task ClearStateAsync<T>(string stateName, GrainId grainId, IGrainState<T> grainState)
    {
        ArgumentNullException.ThrowIfNull(grainState);
        var key = $"{grainId}|{stateName}";
        lock (_locks.GetOrAdd(key, static _ => new Lock()))
        {
            var path = FilePath(key);
            if (File.Exists(path))
            {
                ValidateClearETag(path, grainState.ETag);
                File.Delete(path);
            }

            grainState.State = CreateDefault<T>();
            grainState.ETag = null;
            grainState.RecordExists = false;
            return Task.CompletedTask;
        }
    }

    private static void ValidateWriteETag(string path, string? expectedETag)
    {
        if (File.Exists(path))
        {
            var existing = DigitalBrain.Invocation.RuntimeProtocol.Deserialize(File.ReadAllBytes(path), typeof(StoredGrainEnvelope)) as StoredGrainEnvelope;
            if (expectedETag is not null && existing is not null && !string.Equals(existing.ETag, expectedETag, StringComparison.Ordinal))
            {
                throw new InconsistentStateException("ETag mismatch writing local grain state.", existing.ETag, expectedETag);
            }
        }
        else if (expectedETag is not null)
        {
            throw new InconsistentStateException("Grain state record was deleted before write.", string.Empty, expectedETag);
        }
    }

    private static void ValidateClearETag(string path, string? expectedETag)
    {
        if (expectedETag is null)
        {
            return;
        }

        var existing = DigitalBrain.Invocation.RuntimeProtocol.Deserialize(File.ReadAllBytes(path), typeof(StoredGrainEnvelope)) as StoredGrainEnvelope;
        if (existing is not null && !string.Equals(existing.ETag, expectedETag, StringComparison.Ordinal))
        {
            throw new InconsistentStateException("ETag mismatch clearing local grain state.", existing.ETag, expectedETag);
        }
    }

    private (string Format, byte[] Payload) Encode<T>(T value)
    {
        try
        {
            return ("json", JournalPayloads.EncodeState(value));
        }
        catch (JournalPayloadException) when (_serializer is not null)
        {
            return ("orleans", _serializer.SerializeToArray(value));
        }
    }

    private T Decode<T>(string format, byte[] payload)
    {
        if (string.Equals(format, "orleans", StringComparison.Ordinal))
        {
            if (_serializer is null)
            {
                throw new InvalidOperationException($"Orleans serializer is required to read grain state {typeof(T).FullName}.");
            }

            return _serializer.Deserialize<T>(payload) ?? CreateDefault<T>();
        }

        return JournalPayloads.DecodeState<T>(payload) ?? CreateDefault<T>();
    }

    [System.Diagnostics.CodeAnalysis.UnconditionalSuppressMessage("Trimming", "IL2091", Justification = "Grain state types and their parameterless constructors are preserved by AotPreservationGenerator and Orleans serializers.")]
    private static T CreateDefault<T>()
        => typeof(T).IsValueType ? default! : Activator.CreateInstance<T>()!;

    private string FilePath(string key)
    {
        var hash = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(key)));
        return Path.Combine(_directory, $"{hash}.json");
    }

    internal sealed record StoredGrainEnvelope(
        string GrainId,
        string StateName,
        string ETag,
        string Format,
        byte[] Payload);
}
