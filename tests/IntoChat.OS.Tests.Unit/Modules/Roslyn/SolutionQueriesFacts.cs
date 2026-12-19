using Microsoft.CodeAnalysis;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Microsoft.Roslyn.Tests;

public sealed class SolutionQueriesFacts
{
    private static readonly string SourceFolder = "src";

    [Theory]
    [InlineData("Components/Aspire/IntoChat.Aspire.csproj", "IntoChat.Aspire", "Aspire", true)]
    [InlineData("Components/Aspire/Contracts/IntoChat.Aspire.Contracts.csproj", "IntoChat.Aspire.Contracts", "Contracts", true)]
    [InlineData("Components/Notes/IntoChat.Notes.csproj", "IntoChat.Notes", "Notes", true)]
    [InlineData("Modules/AI/IntoChat.OS.Modules.AI.csproj", "IntoChat.OS.Modules.AI", "AI", true)]
    [InlineData("Modules/Identity/Contracts/IntoChat.OS.Modules.Identity.Contracts.csproj", "IntoChat.OS.Modules.Identity.Contracts", "Contracts", true)]
    [InlineData("IntoChat.OS.Kernel/IntoChat.OS.Kernel.csproj", "IntoChat.OS.Kernel", "IntoChat.OS.Kernel", true)]
    [InlineData("tests/IntoChat.OS.Tests.Unit/IntoChat.OS.Tests.Unit.csproj", "IntoChat.OS.Tests.Unit", "IntoChat.OS.Tests.Unit", false)]
    public async Task ClusterOfResolvesContainingProjectDirectory(string relativePath, string projectName, string expectedCluster, bool underSourceRoot)
    {
        var root = Path.Combine(Path.GetTempPath(), "intochat-cluster-root");
        var segments = relativePath.Split('/');
        var fullPath = underSourceRoot
            ? Path.Combine([root, SourceFolder, .. segments])
            : Path.Combine([root, .. segments]);

        using var workspace = new AdhocWorkspace();
        var info = ProjectInfo.Create(ProjectId.CreateNewId(projectName), VersionStamp.Create(), projectName, projectName, LanguageNames.CSharp, filePath: fullPath);
        workspace.AddProject(info);

        var map = await SymbolQueryService.MapAsync(
            workspace.CurrentSolution,
            Path.Combine(root, "IntoChat.OS.slnx"),
            new MapQuery(),
            TestContext.Current.CancellationToken);

        var node = Assert.Single(map.Projects);
        Assert.Equal(expectedCluster, node.Cluster);
    }

    [Fact]
    public async Task ClusterOfFallsBackToDefaultWhenFilePathIsNull()
    {
        using var workspace = new AdhocWorkspace();
        var info = ProjectInfo.Create(ProjectId.CreateNewId("VirtualProject"), VersionStamp.Create(), "VirtualProject", "VirtualProject", LanguageNames.CSharp, filePath: null);
        workspace.AddProject(info);

        var map = await SymbolQueryService.MapAsync(
            workspace.CurrentSolution,
            "Virtual.slnx",
            new MapQuery(IncludeDocumentCounts: false),
            TestContext.Current.CancellationToken);

        var node = Assert.Single(map.Projects);
        Assert.Equal("default", node.Cluster);
    }

    [Fact]
    public async Task WorkspaceEngineFindSymbolsAndReferencesReturnsFactualDeclarationAndUsageCounts()
    {
        var ct = TestContext.Current.CancellationToken;
        var tempDir = Directory.CreateTempSubdirectory("intochat-roslyn-locals-");
        try
        {
            var filePath = Path.Combine(tempDir.FullName, "InvoiceCalculator.cs");
            await File.WriteAllTextAsync(
                filePath,
                """
                namespace Billing;

                public sealed class InvoiceCalculator
                {
                    public decimal CalculateTotal(decimal subtotalAmount, decimal taxRate)
                    {
                        var computedTax = subtotalAmount * taxRate;
                        return subtotalAmount + computedTax;
                    }

                    public decimal UnusedHelper() => 0m;

                    public decimal ComputeBatch(decimal a, decimal b, decimal taxRate)
                        => CalculateTotal(a, taxRate) + CalculateTotal(b, taxRate);
                }
                """,
                ct);

            using var engine = new WorkspaceEngine(new MSBuildSolutionLoader(), NullLogger<WorkspaceEngine>.Instance);
            _ = await engine.BeginOpenAsync(tempDir.FullName);
            await engine.WhenReadyAsync(ct);

            var typeSearch = await engine.FindSymbolsAsync(
                new SymbolSearch(Query: "InvoiceCalculator", Path: "InvoiceCalculator.cs", Limit: 50, IncludeLocals: true),
                ct);
            var calcSearch = await engine.FindSymbolsAsync(
                new SymbolSearch(Query: "CalculateTotal", Path: "InvoiceCalculator.cs", Limit: 50, IncludeLocals: true),
                ct);
            var unusedSearch = await engine.FindSymbolsAsync(
                new SymbolSearch(Query: "UnusedHelper", Path: "InvoiceCalculator.cs", Limit: 50),
                ct);

            Assert.Single(typeSearch.Items, static s => s.Name == "InvoiceCalculator" && s.Kind == "NamedType");
            var calculateTotal = Assert.Single(calcSearch.Items, static s => s.Name == "CalculateTotal" && s.Kind == "Method");
            var unusedHelper = Assert.Single(unusedSearch.Items, static s => s.Name == "UnusedHelper" && s.Kind == "Method");

            var calculateRefs = await engine.ReferencesAsync(new ReferenceSearch(SymbolId: calculateTotal.Id), ct);
            var unusedRefs = await engine.ReferencesAsync(new ReferenceSearch(SymbolId: unusedHelper.Id), ct);

            Assert.Equal(2, calculateRefs.Items.Count);
            Assert.Empty(unusedRefs.Items);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }
}
