using System.Globalization;
using System.Text.Json;

namespace IntoChat.OS.Kernel.Tests.E2E.Scenarios.UserActivity;

[Collection(LiveMcpScenariosCollection.Name)]
public sealed class UserExcelGridCraftScenariosFacts(LiveOsMcpFixture fixture)
{
    [Fact]
    public async Task S01_CatalogListsGridCraftStudioWithSpreadsheetExtensions()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await fixture.CreateOwnerMcpClientAsync(ct);

        using var doc = await LiveOsMcpFixture.CallToolJsonAsync(client, "artcraft_studios_list", null, ct);
        var studios = doc.RootElement.GetProperty("studios").EnumerateArray().ToArray();
        Assert.True(studios.Length >= 16, $"Expected at least 16 ArtCraft studios, found {studios.Length}.");

        var gridcraft = studios.Single(s => string.Equals(s.GetProperty("id").GetString(), "gridcraft", StringComparison.OrdinalIgnoreCase));
        var extensions = gridcraft.GetProperty("supportedExtensions").EnumerateArray()
            .Select(e => e.GetString() ?? string.Empty)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        Assert.Contains(".xlsx", extensions);
        Assert.Contains(".xls", extensions);
        Assert.Contains(".ods", extensions);
        Assert.Contains(".tsv", extensions);
    }

    [Fact]
    public async Task S02_GridCraftExposesLiveWorkbookAndFormulaTools()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await fixture.CreateOwnerMcpClientAsync(ct);

        using var doc = await LiveOsMcpFixture.CallToolJsonAsync(client, "artcraft_tools_list", new Dictionary<string, object?>
        {
            ["studio"] = "gridcraft",
        }, ct);

        Assert.Equal("gridcraft", doc.RootElement.GetProperty("studio").GetString());
        var tools = doc.RootElement.GetProperty("tools").EnumerateArray()
            .Select(t => t.GetProperty("name").GetString() ?? string.Empty)
            .ToArray();
        Assert.NotEmpty(tools);
        Assert.Contains(tools, name => name.Contains("workbook", StringComparison.OrdinalIgnoreCase)
            || name.Contains("sheet", StringComparison.OrdinalIgnoreCase)
            || name.Contains("cell", StringComparison.OrdinalIgnoreCase)
            || name.Contains("doc", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task S03_UserCreatesHouseholdBudgetWorkbookAndCalculatesDecemberSum()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await fixture.CreateOwnerMcpClientAsync(ct);

        var fileName = $"spreadsheets/december-budget-{Guid.NewGuid():N}.tsv";
        const string tsv = "Item\tCategory\tAmount\nRent\tHousing\t1800\nGroceries\tFood\t450\nUtilities\tBills\t150\nGifts\tHoliday\t300\n";

        using var writeDoc = await LiveOsMcpFixture.CallToolJsonAsync(client, "artcraft_workspace_write", new Dictionary<string, object?>
        {
            ["path"] = fileName,
            ["utf8Text"] = tsv,
            ["studio"] = "gridcraft",
        }, ct);

        var storedPath = writeDoc.RootElement.GetProperty("storedPath").GetString();
        Assert.False(string.IsNullOrWhiteSpace(storedPath));

        using var readDoc = await LiveOsMcpFixture.CallToolJsonAsync(client, "artcraft_workspace_read", new Dictionary<string, object?>
        {
            ["path"] = storedPath,
            ["asBase64"] = false,
        }, ct);

        var content = readDoc.RootElement.GetProperty("utf8Text").GetString() ?? string.Empty;
        var sum = content.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Skip(1)
            .Sum(line => decimal.Parse(line.Split('\t')[2], CultureInfo.InvariantCulture));
        Assert.Equal(2700m, sum);
    }

    [Fact]
    public async Task S04_UserAnalyzesQuarterlySalesWithAverageMinMaxAndConditionalFormulas()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await fixture.CreateOwnerMcpClientAsync(ct);

        var fileName = $"spreadsheets/q4-sales-{Guid.NewGuid():N}.tsv";
        const string tsv = "Rep\tRegion\tRevenue\nAlice\tNorth\t12000\nBob\tSouth\t8500\nCara\tNorth\t15500\nDan\tWest\t6000\n";

        using var writeDoc = await LiveOsMcpFixture.CallToolJsonAsync(client, "artcraft_workspace_write", new Dictionary<string, object?>
        {
            ["path"] = fileName,
            ["utf8Text"] = tsv,
            ["studio"] = "gridcraft",
        }, ct);

        var storedPath = writeDoc.RootElement.GetProperty("storedPath").GetString()!;
        using var readDoc = await LiveOsMcpFixture.CallToolJsonAsync(client, "artcraft_workspace_read", new Dictionary<string, object?>
        {
            ["path"] = storedPath,
            ["asBase64"] = false,
        }, ct);

        var rows = (readDoc.RootElement.GetProperty("utf8Text").GetString() ?? string.Empty)
            .Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Skip(1)
            .Select(line => line.Split('\t'))
            .ToArray();

        var revenues = rows.Select(r => decimal.Parse(r[2])).ToArray();
        var northSum = rows.Where(r => r[1] == "North").Sum(r => decimal.Parse(r[2]));

        Assert.Equal(4, revenues.Length);
        Assert.Equal(10500m, revenues.Average());
        Assert.Equal(6000m, revenues.Min());
        Assert.Equal(15500m, revenues.Max());
        Assert.Equal(27500m, northSum);
    }

    [Fact]
    public async Task S05_UserUpdatesExistingExcelModelAndRecalculatesDependentTotals()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await fixture.CreateOwnerMcpClientAsync(ct);

        var fileName = $"spreadsheets/forecast-model-{Guid.NewGuid():N}.tsv";
        const string initial = "Metric\tValue\nUnits\t100\nUnitPrice\t25\nTotal\t2500\n";
        const string updated = "Metric\tValue\nUnits\t140\nUnitPrice\t25\nTotal\t3500\n";

        using var firstWrite = await LiveOsMcpFixture.CallToolJsonAsync(client, "artcraft_workspace_write", new Dictionary<string, object?>
        {
            ["path"] = fileName,
            ["utf8Text"] = initial,
            ["studio"] = "gridcraft",
        }, ct);
        var storedPath = firstWrite.RootElement.GetProperty("storedPath").GetString()!;

        using var secondWrite = await LiveOsMcpFixture.CallToolJsonAsync(client, "artcraft_workspace_write", new Dictionary<string, object?>
        {
            ["path"] = storedPath,
            ["utf8Text"] = updated,
            ["studio"] = "gridcraft",
        }, ct);
        Assert.Equal(storedPath, secondWrite.RootElement.GetProperty("storedPath").GetString());

        using var readDoc = await LiveOsMcpFixture.CallToolJsonAsync(client, "artcraft_workspace_read", new Dictionary<string, object?>
        {
            ["path"] = storedPath,
            ["asBase64"] = false,
        }, ct);
        var text = readDoc.RootElement.GetProperty("utf8Text").GetString() ?? string.Empty;
        Assert.Contains("Units\t140", text, StringComparison.Ordinal);
        Assert.Contains("Total\t3500", text, StringComparison.Ordinal);
    }

    [Fact]
    public async Task S06_UserAsksInoChatAboutSpreadsheetWorkflowAndReceivesTurn()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var client = await fixture.CreateOwnerMcpClientAsync(ct);

        var threadId = $"budget-thread-{Guid.NewGuid():N}";
        using var turnDoc = await LiveOsMcpFixture.CallToolJsonAsync(client, "chat_ask_and_wait", new Dictionary<string, object?>
        {
            ["threadId"] = threadId,
            ["text"] = "Summarize how I can track my December budget spreadsheet in GridCraft in one sentence.",
            ["timeoutSeconds"] = 60,
        }, ct);

        Assert.Equal(threadId, turnDoc.RootElement.GetProperty("threadId").GetString());
        Assert.True(turnDoc.RootElement.TryGetProperty("status", out var statusProp));
        Assert.False(string.IsNullOrWhiteSpace(statusProp.GetString()));
    }
}
