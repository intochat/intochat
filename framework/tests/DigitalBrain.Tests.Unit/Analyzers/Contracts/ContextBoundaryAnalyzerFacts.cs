using DigitalBrain.Analyzers.Contracts;
using Microsoft.CodeAnalysis;

namespace DigitalBrain.Analyzers.Tests.Unit.Contracts;

public sealed class ContextBoundaryAnalyzerFacts
{
    private static readonly string[] HigherContexts = ["Identity", "Roslyn", "Mesh", "ComputeFabric", "AI", "Plugins", "Workspace"];
    [Fact]
    public void IsAnErrorOnByDefault()
    {
        Assert.Equal("DB0053", Rules.ContextBoundary.Id);
        Assert.Equal(DiagnosticSeverity.Error, Rules.ContextBoundary.DefaultSeverity);
        Assert.True(Rules.ContextBoundary.IsEnabledByDefault);
    }

    [Fact]
    public void InfrastructureIsTheLowestLeafOfTheDag()
    {
        Assert.True(ContextBoundaryAnalyzer.IsAllowed("Workspace", "Infrastructure"));
        Assert.True(ContextBoundaryAnalyzer.IsAllowed("AI", "Infrastructure"));
        Assert.True(ContextBoundaryAnalyzer.IsAllowed("Plugins", "Infrastructure"));
        Assert.True(ContextBoundaryAnalyzer.IsAllowed("Identity", "Infrastructure"));
        Assert.All(HigherContexts, context =>
            Assert.False(ContextBoundaryAnalyzer.IsAllowed("Infrastructure", context)));
    }

    [Fact]
    public void ContextMayNotNameAHigherOrUnrelatedContext()
    {
        Assert.False(ContextBoundaryAnalyzer.IsAllowed("Identity", "AI"));
        Assert.False(ContextBoundaryAnalyzer.IsAllowed("Plugins", "Workspace"));
        Assert.True(ContextBoundaryAnalyzer.IsAllowed("Workspace", "Plugins"));
        Assert.True(ContextBoundaryAnalyzer.IsAllowed("Plugins", "AI"));
        Assert.True(ContextBoundaryAnalyzer.IsAllowed("AI", "Identity"));
    }

    [Theory]
    [InlineData("C:\\repo\\src\\IntoChat.OS.Core\\Contexts\\Workspace\\File.cs", "Workspace")]
    [InlineData("/repo/src/IntoChat.OS.Core/Contexts/AI/File.cs", "AI")]
    [InlineData("/repo/src/IntoChat.OS.Core/Contexts/Infrastructure/Platform/File.cs", "Infrastructure")]
    [InlineData("/repo/src/IntoChat.OS.Core/File.cs", null)]
    public void ContextOfPathReadsTheFirstContextSegment(string path, string? expected)
        => Assert.Equal(expected, ContextBoundaryAnalyzer.ContextOfPath(path));

    [Fact]
    public Task AWorkspaceFileNamesAnInfrastructureTypeWithoutADiagnostic()
    {
        var test = Verify<ContextBoundaryAnalyzer>.Create("");
        test.TestState.Sources.Add(("Contexts/Infrastructure/PlatformProbe.cs", """
            public sealed class PlatformProbe
            {
                public int Value => 1;
            }
            """));
        test.TestState.Sources.Add(("Contexts/Workspace/WorkspaceProbe.cs", """
            public sealed class WorkspaceProbe
            {
                public int Read() => new PlatformProbe().Value;
            }
            """));
        return test.RunAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public Task ReportsAContextNamingAnotherContextsImplementation()
    {
        var test = Verify<ContextBoundaryAnalyzer>.Create("");
        test.TestState.Sources.Add(("Contexts/Workspace/HigherProbe.cs", """
            public sealed class HigherProbe
            {
                public int Value => 1;
            }
            """));
        test.TestState.Sources.Add(("Contexts/Plugins/OutOfDag.cs", """
            public sealed class OutOfDag
            {
                public int Read() => new {|DB0053:HigherProbe|}().Value;
            }
            """));
        return test.RunAsync(TestContext.Current.CancellationToken);
    }

    [Fact]
    public Task ReportsInfrastructureNamingAnyOtherContext()
    {
        var test = Verify<ContextBoundaryAnalyzer>.Create("");
        test.TestState.Sources.Add(("Contexts/AI/AiProbe.cs", """
            public sealed class AiProbe { }
            """));
        test.TestState.Sources.Add(("Contexts/Infrastructure/PlatformProbe.cs", """
            public sealed class PlatformProbe
            {
                public {|DB0053:AiProbe|}? Value { get; }
            }
            """));
        return test.RunAsync(TestContext.Current.CancellationToken);
    }
}
