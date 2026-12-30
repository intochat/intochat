using System.Text.Json;
using IntoChat.Invocation;
using IntoChat.Sdk.Orleans;
using IntoChat.Sdk.Storage;
using IntoChat.Sdk.Storage.Operations;
using IntoChat.Sdk.Storage.Signals;
using IntoChat.Sdk.UI;
using IntoChat.Software.Files.Internal;
using IntoChat.Testing;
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
        var view = ViewQuery.From(screen.Render());

        view.AssertContainsText("Save Figcraft Document");
        view.AssertContainsText("Save to This PC (Windows Dialog)");
        view.AssertHasCommandSignal("files.picker.native-dialog");
        view.AssertHasCommandSignal("files.picker.confirm");
        view.AssertHasCommandSignal("files.picker.cancel");
        Assert.Null(view.TryFind(static n => n.Key?.StartsWith("picker:confirm:", StringComparison.Ordinal) == true));
        view.AssertNoKey("panel:inspector");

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
        var view = ViewQuery.From(screen.Render());

        view.AssertContainsText("Open in Figcraft");
        var entryRows = view.FindByKind("fileEntryRow");
        Assert.Contains(entryRows, static r => r.GetString("name") == "design");
        Assert.Contains(entryRows, static r => r.GetString("name") == "IntoChat.figcraft");
        Assert.DoesNotContain(entryRows, static r => r.GetString("name") == "notes.txt");
    }

    [Fact]
    public async Task FilesScreen_OpenIntent_Includes_Encoded_DocPath_And_NewMenu()
    {
        var mount = new HierarchicalTestMount();
        var state = new InMemoryPersistentState<FilesScreenState>();
        var screen = new FilesScreen(state, mount);

        await screen.On(new FilesOpen());
        var view = ViewQuery.From(screen.Render());

        view.AssertContainsStringValue("figcraft?doc=storage%3A%2F%2Fworkspace%2FIntoChat.figcraft");
        var newMenu = view.Find("btn:files-new");
        newMenu.AssertContainsText("FigCraft Design (.figcraft)");
        view.AssertHasKind("breadcrumbBar");
        view.AssertHasKind("statusBar");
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
        var pickerView = ViewQuery.From(screen.Render());
        pickerView.AssertContainsText("Open in Figcraft");
        Assert.Contains(pickerView.FindByKind("fileEntryRow"), static r => r.GetString("name")?.Contains("screenshot", StringComparison.Ordinal) == true);

        // Opening standalone Files must exit picker mode and render Explorer + Inspector cleanly
        await screen.On(new FilesOpen());
        var explorerView = ViewQuery.From(screen.Render());
        explorerView.AssertHasKey("panel:inspector");
        explorerView.AssertDoesNotContainText("Open in Figcraft");

        // Grid view with emoji filename must also serialize cleanly
        await screen.On(new FilesToggleViewMode("grid"));
        var gridView = ViewQuery.From(screen.Render());
        gridView.AssertHasKind("fileGridCard");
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
