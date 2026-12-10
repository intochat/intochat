namespace IntoChat.OS.Modules.Microsoft.Roslyn.Tests;

public sealed class SolutionQueriesFacts
{
    private static readonly string SourceFolder = "src";

    [Theory]
    [InlineData("Components/Aspire/IntoChat.Aspire.csproj", "IntoChat.Aspire", "Components/Aspire", true)]
    [InlineData("Components/Aspire/Contracts/IntoChat.Aspire.Contracts.csproj", "IntoChat.Aspire.Contracts", "Components/Aspire", true)]
    [InlineData("Components/Notes/IntoChat.Notes.csproj", "IntoChat.Notes", "Components/Notes", true)]
    [InlineData("Modules/AI/IntoChat.OS.Modules.AI.csproj", "IntoChat.OS.Modules.AI", "Modules/AI", true)]
    [InlineData("Modules/Identity/Contracts/IntoChat.OS.Modules.Identity.Contracts.csproj", "IntoChat.OS.Modules.Identity.Contracts", "Modules/Identity", true)]
    [InlineData("IntoChat.OS.Kernel/IntoChat.OS.Kernel.csproj", "IntoChat.OS.Kernel", "IntoChat.OS.Kernel", true)]
    [InlineData("tests/IntoChat.OS.Tests.Unit/IntoChat.OS.Tests.Unit.csproj", "IntoChat.OS.Tests.Unit", "IntoChat.OS.Tests.Unit", false)]
    public void ClusterOfSplitsComponentsAndModulesPerUnit(string relativePath, string projectName, string expectedCluster, bool underSourceRoot)
    {
        var root = Path.Combine(Path.GetTempPath(), "intochat-cluster-root");
        var segments = relativePath.Split('/');
        var fullPath = underSourceRoot
            ? Path.Combine([root, SourceFolder, .. segments])
            : Path.Combine([root, .. segments]);

        var cluster = SolutionQueries.ClusterOf(root, fullPath, projectName);

        Assert.Equal(expectedCluster, cluster);
    }

    [Fact]
    public void ClusterOfFallsBackToProjectNameWhenFilePathIsNull()
        => Assert.Equal("VirtualProject", SolutionQueries.ClusterOf(null, null, "VirtualProject"));

    [Fact]
    public async Task FindSymbolsWithIncludeLocals_AndReferences_ReturnsFactualLocalAndParameterUsageCounts()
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
                        var unusedDraft = 0m;
                        return subtotalAmount + computedTax;
                    }
                }
                """,
                ct);

            using var loaded = await new DevBoxRoslynWorkspaceLoader().LoadAsync(tempDir.FullName, ct);
            var solution = loaded.Workspace.CurrentSolution;
            var symbols = await SolutionQueries.FindSymbolsAsync(
                solution,
                new SymbolSearch(Path: "InvoiceCalculator.cs", Limit: 50, IncludeLocals: true),
                ct);

            var computedTax = Assert.Single(symbols.Items, static s => s.Name == "computedTax" && s.Kind == "Local");
            var unusedDraft = Assert.Single(symbols.Items, static s => s.Name == "unusedDraft" && s.Kind == "Local");
            var subtotalParam = Assert.Single(symbols.Items, static s => s.Name == "subtotalAmount" && s.Kind == "Parameter");

            var computedTaxRefs = await SolutionQueries.ReferencesAsync(
                solution,
                new ReferenceSearch(SymbolId: computedTax.Id),
                ct);
            var unusedDraftRefs = await SolutionQueries.ReferencesAsync(
                solution,
                new ReferenceSearch(SymbolId: unusedDraft.Id),
                ct);
            var subtotalRefs = await SolutionQueries.ReferencesAsync(
                solution,
                new ReferenceSearch(SymbolId: subtotalParam.Id),
                ct);

            Assert.Single(computedTaxRefs.Items);
            Assert.Empty(unusedDraftRefs.Items);
            Assert.Equal(2, subtotalRefs.Items.Count);
        }
        finally
        {
            tempDir.Delete(recursive: true);
        }
    }
}
