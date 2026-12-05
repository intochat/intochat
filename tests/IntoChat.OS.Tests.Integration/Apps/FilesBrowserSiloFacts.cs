using System.Text.Json;
using DigitalBrain;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Runtime.Http.Surface;
using DigitalBrain.Runtime.Orleans.Hosting;
using IntoChat.OS.Apps.Tests.Integration.Ino;
using IntoChat.OS.Modules.Apps;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Apps.Tests.Integration;

// Headless FilesBrowserNeuron on a real Orleans silo: proves both read-only queries and mutating commands
// work end-to-end through NeuronSurface.Call (the exact transport backing NeuronsGrpcService.Call / Flutter callNeuron).
[Collection(nameof(InoSiloCollection))]
public sealed class FilesBrowserSiloFacts(InoSiloFixture fixture)
{
    private static readonly TimeSpan WaitLimit = TimeSpan.FromSeconds(15);

    [Fact]
    public async Task Files_browser_queries_and_mutations_work_end_to_end_via_neuron_surface_on_real_silo()
    {
        var ct = TestContext.Current.CancellationToken;
        var brain = fixture.NewBrain("files");
        var brainId = new BrainId(brain);
        using var person = fixture.AsPerson(brain);

        var browser = SiloNeurons.Get<IFilesBrowser>(fixture.Services, FilesBrowserDefaults.Id(brainId));
        var surface = fixture.Services.GetRequiredService<NeuronSurface>();
        var neuronKey = $"{brain}/{FilesBrowserDefaults.DefaultKey}";

        // Wait briefly for FilesHost to seed the default storage root on brain activation.
        StorageSummaryDto[] storages = [];
        var deadline = DateTimeOffset.UtcNow + WaitLimit;
        while (DateTimeOffset.UtcNow < deadline)
        {
            var rawStorages = await surface.Call(FilesBrowserDefaults.TypeName, neuronKey, nameof(IFilesBrowser.ListStorages), "[]", ct);
            Assert.NotNull(rawStorages);
            Assert.Equal(JsonValueKind.Array, rawStorages!.Value.ValueKind);
            storages = JsonSerializer.Deserialize(rawStorages.Value.GetRawText(), FilesBrowserJsonContext.Default.StorageSummaryDtoArray) ?? [];
            if (storages.Any(s => s.Error is null))
            {
                break;
            }

            await Task.Delay(100, ct);
        }

        var healthy = Assert.Single(storages.Where(s => s.Error is null).Take(1));

        // 1. Browse roots & root folder via NeuronSurface.Call (exact positional args Flutter sends)
        var rootsJson = await surface.Call(
            FilesBrowserDefaults.TypeName,
            neuronKey,
            nameof(IFilesBrowser.Browse),
            JsonSerializer.Serialize(new object?[] { healthy.Connection, null, null, 100 }),
            ct);
        Assert.NotNull(rootsJson);
        var roots = JsonSerializer.Deserialize(rootsJson!.Value.GetRawText(), FilesBrowserJsonContext.Default.DirectoryPageDto)!;
        Assert.Null(roots.Error);
        Assert.NotEmpty(roots.Items);

        var rootFolder = roots.Items[0];
        var folderJson = await surface.Call(
            FilesBrowserDefaults.TypeName,
            neuronKey,
            nameof(IFilesBrowser.Browse),
            JsonSerializer.Serialize(new object?[] { healthy.Connection, rootFolder.ItemId, null, 100 }),
            ct);
        var folderPage = JsonSerializer.Deserialize(folderJson!.Value.GetRawText(), FilesBrowserJsonContext.Default.DirectoryPageDto)!;
        Assert.Null(folderPage.Error);
        Assert.Equal(rootFolder.ItemId, folderPage.FolderId);
        Assert.NotEmpty(folderPage.Breadcrumbs);

        // 2. Mutating command: CreateFolder via NeuronSurface.Call (proves non-[ReadOnlyCall] writes work via callNeuron)
        var subFolderName = $"silo-dir-{Guid.NewGuid():N}";
        var mkdirJson = await surface.Call(
            FilesBrowserDefaults.TypeName,
            neuronKey,
            nameof(IFilesBrowser.CreateFolder),
            JsonSerializer.Serialize(new object?[] { healthy.Connection, rootFolder.ItemId, subFolderName }),
            ct);
        Assert.NotNull(mkdirJson);
        var mkdirOp = JsonSerializer.Deserialize(mkdirJson!.Value.GetRawText(), FilesBrowserJsonContext.Default.OperationStatusDto)!;
        Assert.False(string.IsNullOrWhiteSpace(mkdirOp.Id));

        // 3. Mutating command: WriteTextFile via NeuronSurface.Call with integer ConflictPolicy (0 = Fail)
        var fileName = $"silo-note-{Guid.NewGuid():N}.md";
        var writeJson = await surface.Call(
            FilesBrowserDefaults.TypeName,
            neuronKey,
            nameof(IFilesBrowser.WriteTextFile),
            JsonSerializer.Serialize(new object?[] { healthy.Connection, rootFolder.ItemId, fileName, "# Silo Headless Files\nVerified via NeuronSurface.", (int)ConflictPolicy.Fail }),
            ct);
        Assert.NotNull(writeJson);
        var writeOp = JsonSerializer.Deserialize(writeJson!.Value.GetRawText(), FilesBrowserJsonContext.Default.OperationStatusDto)!;
        Assert.False(string.IsNullOrWhiteSpace(writeOp.Id));

        // Wait for the written file to appear in Browse
        DirectoryEntryDto? created = null;
        deadline = DateTimeOffset.UtcNow + WaitLimit;
        while (DateTimeOffset.UtcNow < deadline)
        {
            var listed = await browser.Browse(healthy.Connection, rootFolder.ItemId, ct: ct);
            created = listed.Items.FirstOrDefault(i => string.Equals(i.Name, fileName, StringComparison.Ordinal));
            if (created is not null)
            {
                break;
            }

            await Task.Delay(100, ct);
        }

        Assert.NotNull(created);
        Assert.Equal("file", created!.Kind);
        Assert.Contains(fileName, created.NeuronUri, StringComparison.OrdinalIgnoreCase);

        // 4. Preview & Search via NeuronSurface.Call
        var previewJson = await surface.Call(
            FilesBrowserDefaults.TypeName,
            neuronKey,
            nameof(IFilesBrowser.Preview),
            JsonSerializer.Serialize(new object?[] { healthy.Connection, created.ItemId }),
            ct);
        var preview = JsonSerializer.Deserialize(previewJson!.Value.GetRawText(), FilesBrowserJsonContext.Default.FilePreviewDto)!;
        Assert.Equal("markdown", preview.Kind);
        Assert.Contains("Silo Headless Files", preview.TextContent, StringComparison.Ordinal);

        var searchJson = await surface.Call(
            FilesBrowserDefaults.TypeName,
            neuronKey,
            nameof(IFilesBrowser.Search),
            JsonSerializer.Serialize(new object?[] { fileName[..14], null, null, true }),
            ct);
        var search = JsonSerializer.Deserialize(searchJson!.Value.GetRawText(), FilesBrowserJsonContext.Default.SearchResultsDto)!;
        Assert.Contains(search.Groups.SelectMany(g => g.Items), i => string.Equals(i.Name, fileName, StringComparison.Ordinal));

        // 5. Rename via NeuronSurface.Call
        var renamedName = $"silo-renamed-{Guid.NewGuid():N}.md";
        var renameJson = await surface.Call(
            FilesBrowserDefaults.TypeName,
            neuronKey,
            nameof(IFilesBrowser.Rename),
            JsonSerializer.Serialize(new object?[] { healthy.Connection, created.ItemId, renamedName }),
            ct);
        Assert.NotNull(renameJson);

        // 6. ListOperations via NeuronSurface.Call
        var opsJson = await surface.Call(FilesBrowserDefaults.TypeName, neuronKey, nameof(IFilesBrowser.ListOperations), "[]", ct);
        Assert.NotNull(opsJson);
        Assert.Equal(JsonValueKind.Array, opsJson!.Value.ValueKind);
        var ops = JsonSerializer.Deserialize(opsJson.Value.GetRawText(), FilesBrowserJsonContext.Default.OperationStatusDtoArray)!;
        Assert.Contains(ops, o => o.Id == mkdirOp.Id);
        Assert.Contains(ops, o => o.Id == writeOp.Id);
    }
}
