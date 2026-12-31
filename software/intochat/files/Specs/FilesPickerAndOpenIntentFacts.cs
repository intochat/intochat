using System.Text.Json;
using IntoChat.Invocation;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Operations;
using IntoChat.Sdk.Storage.Signals;
using IntoChat.Sdk.UI;
using IntoChat.Software.Files.Internal;
using Xunit;

namespace IntoChat.Software.Files.Specs;

public sealed class FilesPickerAndOpenIntentFacts
{
    [Fact]
    public async Task FilesScreen_SaveFile_Signal_Renders_Clean_Picker_And_Emits_Typed_DigitalBrain_Signals()
    {
        var sink = new RecordingSignalSink();
        var state = new InMemoryPersistentState<FilesScreenState>();
        var screen = new FilesScreen(state, mounts: null, signalSink: sink);

        await screen.On(new SaveFile(RequestId: "save-1", SuggestedName: "IntoChat.figcraft", CallerAppId: "figcraft"));
        var json = ViewValidation.Serialize(screen.Render());

        Assert.Contains("Save Figcraft Document", json, StringComparison.Ordinal);
        var expectedDialogLabel = OperatingSystem.IsMacOS()
            ? "Save on This Mac"
            : OperatingSystem.IsLinux()
                ? "Save on This Computer"
                : "Save to This PC (Windows Dialog)";
        Assert.Contains(expectedDialogLabel, json, StringComparison.Ordinal);
        Assert.Contains("files.picker.native-dialog", json, StringComparison.Ordinal);
        Assert.Contains("files.picker.confirm", json, StringComparison.Ordinal);
        Assert.Contains("files.picker.cancel", json, StringComparison.Ordinal);
        Assert.DoesNotContain("picker:confirm:", json, StringComparison.Ordinal);
        Assert.DoesNotContain("panel:inspector", json, StringComparison.Ordinal);

        await screen.On(new FilesTriggerNativeDialog());
        Assert.Contains(sink.Published, static s => s is RequestNativeFileDialog { RequestId: "save-1", Kind: NativeFileDialogKind.Save, SuggestedName: "IntoChat.figcraft" });

        await screen.On(new FilesConfirmPicker());
        Assert.Contains(sink.Published, static s => s is SaveTargetSelected { RequestId: "save-1" } st && st.Target.Value == "storage://workspace/IntoChat.figcraft");
    }

    [Fact]
    public async Task FilesScreen_SelectFiles_Signal_Emits_FilesSelected_And_Cancel_Emits_FileSelectionCancelled()
    {
        var sink = new RecordingSignalSink();
        var mount = new HierarchicalTestMount();
        var state = new InMemoryPersistentState<FilesScreenState>();
        var screen = new FilesScreen(state, mount, signalSink: sink);

        await screen.On(new SelectFiles(RequestId: "fs-42", CallerAppId: "figcraft", Extensions: [".figcraft"]));
        await screen.On(new FilesConfirmPicker());
        Assert.Contains(sink.Published, static s => s is FilesSelected { RequestId: "fs-42" } fs && fs.Files.Length == 1 && fs.Files[0].Value == "storage://workspace/IntoChat.figcraft");

        await screen.On(new SelectFiles(RequestId: "fs-99", CallerAppId: "figcraft"));
        await screen.On(new FilesCancelPicker());
        Assert.Contains(sink.Published, static s => s is FileSelectionCancelled { RequestId: "fs-99" });
    }

    private sealed class RecordingSignalSink : IGrainSignalSink
    {
        public List<Signal> Published { get; } = [];

        public Task PublishAsync(NeuronId source, Signal signal, bool ephemeral = false, CancellationToken ct = default)
        {
            Published.Add(signal);
            return Task.CompletedTask;
        }
    }

    [Fact]
    public async Task FilesScreen_SelectFiles_Signal_Keeps_Folders_Navigable_Under_Extension_Filter()
    {
        var mount = new HierarchicalTestMount();
        var state = new InMemoryPersistentState<FilesScreenState>();
        var screen = new FilesScreen(state, mount);

        await screen.On(new SelectFiles(RequestId: "fs-1", CallerAppId: "figcraft", Extensions: [".figcraft"]));
        var json = ViewValidation.Serialize(screen.Render());

        Assert.Contains("Open in Figcraft", json, StringComparison.Ordinal);
        Assert.Contains("design", json, StringComparison.Ordinal);
        Assert.Contains("IntoChat.figcraft", json, StringComparison.Ordinal);
        Assert.DoesNotContain("notes.txt", json, StringComparison.Ordinal);
        Assert.Contains("\"kind\":\"fileEntryRow\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FilesScreen_OpenIntent_Includes_Encoded_DocPath_And_NewMenu()
    {
        var mount = new HierarchicalTestMount();
        var state = new InMemoryPersistentState<FilesScreenState>();
        var screen = new FilesScreen(state, mount);

        await screen.On(new FilesOpen());
        var json = ViewValidation.Serialize(screen.Render());

        Assert.Contains("figcraft?doc=storage%3A%2F%2Fworkspace%2FIntoChat.figcraft", json, StringComparison.Ordinal);
        Assert.Contains("btn:files-new", json, StringComparison.Ordinal);
        Assert.Contains("FigCraft Design (.figcraft)", json, StringComparison.Ordinal);
        Assert.Contains("\"kind\":\"breadcrumbBar\"", json, StringComparison.Ordinal);
        Assert.Contains("\"kind\":\"statusBar\"", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task FilesToolContributor_OpenInStudio_Returns_Valid_Escaped_Json_For_Windows_Paths()
    {
        var contributor = new FilesToolContributor();
        using var args = JsonDocument.Parse("""{"uri":"E:\\intochat\\intochat\\design\\IntoChat.figcraft"}""");
        var raw = await contributor.InvokeAsync(new BrainId("owner"), FilesToolContributor.OpenInStudioTool, args.RootElement, TestContext.Current.CancellationToken);

        using var parsed = JsonDocument.Parse(raw);
        Assert.True(parsed.RootElement.GetProperty("ok").GetBoolean());
        Assert.Equal("figcraft", parsed.RootElement.GetProperty("appId").GetString());
        Assert.Equal(@"E:\intochat\intochat\design\IntoChat.figcraft", parsed.RootElement.GetProperty("uri").GetString());
    }

    [Fact]
    public async Task FilesScreen_EmojiFilename_Renders_Cleanly_In_Explorer_Grid_And_Picker_And_FilesOpen_Clears_Picker()
    {
        var mount = new HierarchicalTestMount(includeEmojiFile: true);
        var state = new InMemoryPersistentState<FilesScreenState>();
        var screen = new FilesScreen(state, mount);

        // Picker mode with emoji filename on disk must serialize cleanly without emoji-tofu crash
        await screen.On(new SelectFiles(RequestId: "fs-emoji", CallerAppId: "figcraft"));
        var pickerJson = ViewValidation.Serialize(screen.Render());
        Assert.Contains("Open in Figcraft", pickerJson, StringComparison.Ordinal);
        Assert.Contains("screenshot", pickerJson, StringComparison.Ordinal);

        // Opening standalone Files must exit picker mode and render Explorer + Inspector cleanly
        await screen.On(new FilesOpen());
        var explorerJson = ViewValidation.Serialize(screen.Render());
        Assert.Contains("panel:inspector", explorerJson, StringComparison.Ordinal);
        Assert.DoesNotContain("Open in Figcraft", explorerJson, StringComparison.Ordinal);

        // Grid view with emoji filename must also serialize cleanly
        await screen.On(new FilesToggleViewMode("grid"));
        var gridJson = ViewValidation.Serialize(screen.Render());
        Assert.Contains("\"kind\":\"fileGridCard\"", gridJson, StringComparison.Ordinal);
    }

    private sealed class HierarchicalTestMount(bool includeEmojiFile = false) : IStorageMounts, IStorage
    {
        public Task<IReadOnlyList<StorageMount>> ListAsync(BrainId brain, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<StorageMount>>([new StorageMount($"{brain.Value}/local-cloud/default", "workspace", this, StorageSourceKind.Workspace)]);

        public Task<StorageDescriptor> Describe(CancellationToken ct = default)
            => Task.FromResult(new StorageDescriptor("Workspace", "workspace", Quota.Unknown, ItemFlags.Read | ItemFlags.Write));

        public Task<IReadOnlyList<Item>> Roots(CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<Item>>([]);

        public Task<Page<Item>> List(ItemId folder, ListQuery query, CancellationToken ct = default)
            => Task.FromResult(new Page<Item>(
                includeEmojiFile
                    ? [
                        new Item(new ItemId("design 🔥"), "design 🔥", ItemKind.Folder, 0, null, ItemFlags.Read | ItemFlags.Write),
                        new Item(new ItemId("screenshot 😭.png"), "screenshot 😭.png", ItemKind.File, 256, null, ItemFlags.Read | ItemFlags.Write),
                        new Item(new ItemId("IntoChat.figcraft"), "IntoChat.figcraft", ItemKind.File, 128, null, ItemFlags.Read | ItemFlags.Write),
                    ]
                    : [
                        new Item(new ItemId("design"), "design", ItemKind.Folder, 0, null, ItemFlags.Read | ItemFlags.Write),
                        new Item(new ItemId("IntoChat.figcraft"), "IntoChat.figcraft", ItemKind.File, 128, null, ItemFlags.Read | ItemFlags.Write),
                        new Item(new ItemId("notes.txt"), "notes.txt", ItemKind.File, 64, null, ItemFlags.Read | ItemFlags.Write),
                    ],
                null));

        public Task<Item> Stat(ItemId itemId, CancellationToken ct = default)
            => Task.FromResult(new Item(itemId, itemId.Value, ItemKind.File, 128, null, ItemFlags.Read));

        public Task<Content> Read(ItemId itemId, ByteRange? range, CancellationToken ct = default)
            => Task.FromResult(new Content(new byte[] { 1, 2, 3, 4 }, "application/octet-stream", 4));

        public Task<OperationId> Write(WritePlan plan, CancellationToken ct = default)
            => Task.FromResult(new OperationId("op-1"));

        public Task<Page<Item>> Search(SearchQuery query, CancellationToken ct = default)
            => Task.FromResult(new Page<Item>([], null));

        public Task<IReadOnlyList<Item>> Ancestors(ItemId itemId, CancellationToken ct = default)
            => Task.FromResult<IReadOnlyList<Item>>([]);

        public Task<StorageReadStream> OpenRead(ItemId item, ByteRange? range, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<StorageWriteStream> OpenWrite(WritePlan plan, CancellationToken ct = default)
            => throw new NotSupportedException();
    }
}
