using System.Text.Json;
using DigitalBrain.Capabilities.Tools;
using Xunit;

namespace DigitalBrain.Testing.Conformance.Tools;

public sealed record ToolSubject(ITool Tool, string SampleTool, JsonElement SampleArgs);

public abstract class ToolConformance<TTool> : ConformanceHarness<ToolSubject> where TTool : ITool
{
    protected abstract Task<ToolSubject> Connect(CancellationToken ct);

    protected sealed override Task<ToolSubject> ConnectSubject(CancellationToken ct) => Connect(ct);

    protected virtual string MissingTool() => "kit_missing_tool_never_registered";

    [Fact(Timeout = Timeout)]
    public async Task ListReturnsSampleTool()
    {
        var (subject, _) = await Open().ConfigureAwait(false);
        var tools = await subject.Tool.List().ConfigureAwait(false);
        Assert.NotEmpty(tools);
        Assert.All(tools, name => Assert.False(string.IsNullOrWhiteSpace(name)));
        Assert.Contains(subject.SampleTool, tools);
    }

    [Fact(Timeout = Timeout)]
    public async Task RunSampleToolReturnsJson()
    {
        var (subject, ct) = await Open().ConfigureAwait(false);
        var result = await subject.Tool.Run(subject.SampleTool, subject.SampleArgs, ct).ConfigureAwait(false);
        Assert.NotEqual(JsonValueKind.Undefined, result.ValueKind);
    }

    [Fact(Timeout = Timeout)]
    public async Task RunUnknownToolThrows()
    {
        var (subject, ct) = await Open().ConfigureAwait(false);
        using var empty = JsonDocument.Parse("{}");
        await Assert.ThrowsAnyAsync<Exception>(() => subject.Tool.Run(MissingTool(), empty.RootElement.Clone(), ct)).ConfigureAwait(false);
    }

    [Fact(Timeout = Timeout)]
    public async Task RunNonObjectArgumentsThrows()
    {
        var (subject, ct) = await Open().ConfigureAwait(false);
        using var array = JsonDocument.Parse("[1, 2]");
        await Assert.ThrowsAnyAsync<Exception>(() => subject.Tool.Run(subject.SampleTool, array.RootElement.Clone(), ct)).ConfigureAwait(false);
    }
}
