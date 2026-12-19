using System.Threading.Tasks;
using DigitalBrain.Analyzers.Contracts;
using Xunit;

namespace DigitalBrain.Analyzers.Tests.Unit.Contracts;

public sealed class ShareableContractAnalyzerFacts
{
    [Fact]
    public Task Valid_shareable_contracts_screens_and_local_invocations_report_nothing() => Verify<ShareableContractAnalyzer>.Diagnostics(ValidContractSource);

    private const string ValidContractSource = """
        using System;
        using System.Collections.Generic;
        using System.Collections.Immutable;
        using System.Threading;
        using System.Threading.Tasks;
        using DigitalBrain;
        using DigitalBrain.Access;
        using Orleans;

        public enum Mode { Fast, Slow }
        public record ConfigRecord(string Host, int Port);

        [GenerateSerializer]
        public sealed class SerializedPayload { public int Code { get; set; } }

        [Alias("app.alias")]
        public sealed class AliasedPayload { public string Name { get; set; } = ""; }

        [Shareable]
        public interface ISubContract { Task Ping(); }

        [Shareable]
        public interface IValidComprehensiveContract
        {
            static string KeyOf(string id) => "items/" + id;
            void Reset();
            Task Execute();
            Task<int> GetCount(int a, double b, decimal c, bool flag, Guid id, DateTime dt, DateTimeOffset dto, TimeSpan ts, Mode mode, CancellationToken ct);
            Task<string> GetString();
            Task<byte[]> GetBytes(byte[] rawData);
            Task<ConfigRecord> GetConfig();
            Task<SerializedPayload> GetPayload();
            Task<AliasedPayload> GetAliased();
            Task<ISubContract> GetSub();
            Task<int?> GetNullableInt();
            ValueTask PingValue();
            ValueTask<string> GetStringValue();
            Task<List<string>> GetList();
            Task<Dictionary<string, int>> GetMap();
            Task<ImmutableArray<byte>> GetImmutable();
            Task<(int, string)> GetTuple();
            Task<Tuple<string, int>> GetClassTuple();
        }

        [Shareable]
        public sealed class ShareableMiniApp : IScreen { }

        public interface ILocalService { Task DoWork(); }
        public sealed class LocalCaller : Neuron
        {
            public Task Invoke() => Get<ILocalService>("local-service").DoWork();
        }
        """;

    [Fact]
    public Task Invalid_shareable_targets_and_cross_brain_unshareable_calls_report_DB0031() => Verify<ShareableContractAnalyzer>.Diagnostics("""
        using System.Threading.Tasks;
        using DigitalBrain;
        using DigitalBrain.Access;

        [Shareable]
        public class {|DB0031:NotAnInterface|} { }

        [Shareable]
        public abstract class {|DB0031:AbstractMiniApp|} : IScreen { }

        public interface IUnshareable { Task DoWork(); }
        public sealed class Caller : Neuron
        {
            public Task Invoke() => {|DB0031:Get<IUnshareable>("brain:other-brain")|}.DoWork();
        }
        """);

    [Fact]
    public Task Unshareable_parameters_returns_and_modifiers_report_DB0031() => Verify<ShareableContractAnalyzer>.Diagnostics(UnshareableContractSource);

    private const string UnshareableContractSource = """
        using System;
        using System.Collections.Generic;
        using System.IO;
        using System.Threading;
        using System.Threading.Tasks;
        using DigitalBrain.Access;

        public class UnannotatedPayload { }
        public struct UnannotatedStruct { public int Value; }
        public interface IUnannotatedService { }
        public record MyData(int X);

        [Shareable]
        public interface IBadContract
        {
            Task {|DB0031:ProcessStream|}(Stream stream, CancellationToken ct);
            Task<Stream> {|DB0031:GetStreamAsync|}();
            Stream {|DB0031:GetStream|}();
            Task {|DB0031:SendPayload|}(UnannotatedPayload payload);
            Task<UnannotatedPayload> {|DB0031:GetResult|}();
            Task {|DB0031:MethodWithRef|}(ref int counter);
            Task {|DB0031:MethodWithOut|}(out string result);
            Task {|DB0031:MethodWithOutRecord|}(out MyData data);
            int {|DB0031:DirectInt|}();
            string {|DB0031:DirectString|}();
            Task<List<Stream>> {|DB0031:GetStreams|}();
            Task<Dictionary<string, Stream>> {|DB0031:GetStreamMap|}();
            Task {|DB0031:AcceptObject|}(object obj);
            Task<object> {|DB0031:ReturnObject|}();
            Task {|DB0031:RegisterCallback|}(Action callback);
            Task {|DB0031:SendStreamArray|}(Stream[] streams);
            Task {|DB0031:ProcessTuple|}((int Id, Stream Stream) input);
            Task {|DB0031:SendStruct|}(UnannotatedStruct? s);
            Task {|DB0031:PassService|}(IUnannotatedService service);
        }
        """;
}
