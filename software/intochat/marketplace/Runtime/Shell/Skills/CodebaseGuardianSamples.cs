namespace IntoChat.Software.Marketplace.Runtime.Shell.Skills;

internal static class CodebaseGuardianSamples
{
    public static List<(string Action, string Prompt)> BuildIdiomSamples()
    {
        string[] span =
        [
            "Optimize hot-path vector cosine similarity buffer with Span<float> ReadOnlySpan<float> stackalloc TensorPrimitives.CosineSimilarity zero-alloc arraypool #{0}",
            "Replace LINQ float allocations in embedding dot product loop using Memory<float> Span<float> TensorPrimitives.Dot ArrayPool<float>.Shared #{0}",
            "Eliminate heap allocations in binary frame parser using ReadOnlySpan<byte> BinaryPrimitives stackalloc MemoryMarshal #{0}",
            "Vectorize SIMD norm and similarity scoring over contiguous float slab with TensorPrimitives.Norm and Span<float> #{0}",
            "Parse UTF-8 protocol headers zero-allocation with ReadOnlySpan<char> Span<byte> and ArrayPool<byte> #{0}",
        ];
        string[] orleans =
        [
            "Implement Orleans Neuron<TState> grain single-writer state persistence with [GenerateSerializer] [Id(0)] concrete array T[] and ConfigureAwait(true) DB0050 #{0}",
            "Add [ReadOnly] and [AlwaysInterleave] grain query methods on IGrainWithStringKey avoiding DB0050 ConfigureAwait(false) deadlock #{0}",
            "Persist domain ledger records inside Neuron<State> using concrete arrays T[] never List<T> or Dictionary and obeying DB0053 boundary #{0}",
            "Fix Orleans grain reentrancy and single-writer Save(State) serialization with [Alias] and [Id(n)] attributes #{0}",
            "Author stateless worker or single-writer Orleans grain handler obeying DB0050 turn safety and DB0053 context isolation #{0}",
        ];
        string[] aot =
        [
            "Make serialization and logging Native AOT PublishAot=true trim-safe with [JsonSerializable] JsonSerializerContext and [LoggerMessage] source generator #{0}",
            "Eliminate IL2026 IL3050 trim warnings in MCP DTOs using JsonSerializerContext source generation and TimeProvider instead of static wall-clock APIs #{0}",
            "Replace runtime reflection and string.Format logging with [LoggerMessage] partial void telemetry and IsAotCompatible sourcegen #{0}",
            "Configure Native AOT binary options binding with ConfigurationBindingGenerator and zero Reflection.Emit or dynamic Assembly.Load #{0}",
            "Ensure PublishAot closure uses static typed JsonTypeInfo<T> and TimeProvider clock abstraction #{0}",
        ];
        string[] ddd =
        [
            "Model bounded context Aggregate Root with strongly typed Value Objects CapabilityRef BrainId and immutable Signal domain events #{0}",
            "Enforce domain invariants inside Aggregate factory methods and replace raw string IDs primitive obsession with readonly record struct value objects #{0}",
            "Decompose anemic service helper into rich DDD domain entity, explicit domain ports, and CQRS Signal events #{0}",
            "Refactor cross-context coupling into clean DDD anti-corruption layer and domain Signal contracts following SOLID single responsibility #{0}",
            "Design pure domain policy object with Value Object validation and immutable state transitions #{0}",
        ];

        var list = new List<(string Action, string Prompt)>(120);
        for (var i = 0; i < 30; i++)
        {
            list.Add(("use-span-tensor-zero-alloc", string.Format(span[i % span.Length], i)));
            list.Add(("use-orleans-grain-single-writer", string.Format(orleans[i % orleans.Length], i)));
            list.Add(("use-sourcegen-native-aot", string.Format(aot[i % aot.Length], i)));
            list.Add(("use-ddd-aggregate-and-signal", string.Format(ddd[i % ddd.Length], i)));
        }

        return list;
    }

    public static List<(string Action, string Prompt)> BuildReviewSamples()
    {
        string[] swallow =
        [
            "Review diff: empty catch (Exception) {{ }} swallow block silently hides failure without LoggerMessage telemetry #{0}",
            "Review diff: catch {{ return null; }} swallows exception without structured logging or fault Signal #{0}",
            "Review diff: broad try {{ Save(); }} catch (Exception) {{ }} swallow anti-pattern in handler #{0}",
            "Review diff: swallowed IOException and UnauthorizedAccessException with zero LoggerMessage diagnostic #{0}",
        ];
        string[] db0050 =
        [
            "Review diff: Orleans grain Neuron uses await store.WriteAsync().ConfigureAwait(false) triggering DB0050 hazard #{0}",
            "Review diff: [GenerateSerializer] persisted grain state uses List<string> and Dictionary<string,int> instead of concrete T[] arrays #{0}",
            "Review diff: cross-context DB0053 violation calling internal storage directly bypassing owning Neuron grain boundary #{0}",
            "Review diff: non-reentrant Orleans grain performs reentrant self-call without [AlwaysInterleave] risking deadlock and DB0050 #{0}",
        ];
        string[] aot =
        [
            "Review diff: PublishAot project calls JsonSerializer.Serialize(obj) without JsonSerializerContext triggering IL2026 IL3050 reflection #{0}",
            "Review diff: uses Type.GetType Activator.CreateInstance and Assembly.LoadFrom inside AOT binary #{0}",
            "Review diff: uses System.Reflection.Emit DynamicMethod and static wall-clock APIs instead of TimeProvider in Native AOT #{0}",
            "Review diff: reflection GetProperties() and MakeGenericType breaks PublishAot trimming #{0}",
        ];
        string[] anemic =
        [
            "Review diff: anemic domain model with public setters and primitive obsession raw string brainId and accountId everywhere #{0}",
            "Review diff: leaky domain service mutates entity properties directly bypassing aggregate invariants #{0}",
            "Review diff: god-class manager violates SOLID SRP and passes untyped string tuples instead of Value Objects #{0}",
            "Review diff: raw string concatenation for capability identifiers instead of CapabilityRef value object #{0}",
        ];
        string[] clean =
        [
            "Review diff: clean .NET 11 Aggregate with CapabilityRef value object, TimeProvider, [LoggerMessage], Span<float>, and JsonSerializerContext #{0}",
            "Review diff: clean Orleans Neuron<TState> with [Id(n)] concrete T[] arrays, [ReadOnly], ConfigureAwait(true), and Signal event #{0}",
            "Review diff: clean TensorPrimitives.CosineSimilarity over ReadOnlySpan<float> with explicit ArgumentNullException guard and XML doc #{0}",
            "Review diff: clean PublishAot compatible endpoint using TypedResults, JsonTypeInfo, and structured LoggerMessage telemetry #{0}",
        ];

        var list = new List<(string Action, string Prompt)>(125);
        for (var i = 0; i < 25; i++)
        {
            list.Add(("reject-swallow-catch", string.Format(swallow[i % swallow.Length], i)));
            list.Add(("reject-db0050-or-grain-hazard", string.Format(db0050[i % db0050.Length], i)));
            list.Add(("reject-aot-reflection-hazard", string.Format(aot[i % aot.Length], i)));
            list.Add(("reject-anemic-or-primitive-obsession", string.Format(anemic[i % anemic.Length], i)));
            list.Add(("approve-clean-ddd-csharp", string.Format(clean[i % clean.Length], i)));
        }

        return list;
    }
}
