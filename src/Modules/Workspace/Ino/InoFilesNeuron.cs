using System.Text;
using DigitalBrain;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Storage;
using DigitalBrain.Operations;
using IntoChat.OS.Modules.AI.Agents.Signals;
using IntoChat.OS.Modules.Flutter.Conversations;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps;

[DigitalBrain.Neurons.Neuron("ino.files")]
internal sealed partial class InoFilesNeuron(
    ILogger<InoFilesNeuron> logger,
    ICapabilityBroker? broker = null,
    IOperations? operations = null)
    : DigitalBrain.Neurons.Neuron<InoFilesState>, IFiles
{
    private const int KeptWrites = 32;
    private const int Shown = 12;
    private const string Elsewhere = "storage:";

    private ICapabilityBroker Broker => broker ?? throw new InvalidOperationException("No storage is connected in this brain.");
    private BrainWorkspaceFiles Workspace => new(Broker, Id.Brain);

    internal static string LocalDiskKey(BrainId brain) => new NeuronId(brain, "local-disk", "main").ToString();

    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        if (State.Writes.Length > 0)
        {
            await Context.Wires.EnsureBrainWide(typeof(OperationDone), typeof(ConversationChanged));
        }
    }

    public async Task<InoToolResult> Find(string pattern)
    {
        var text = string.IsNullOrWhiteSpace(pattern) ? null : pattern.Trim();
        var found = await CollectMatchesAsync(text);
        if (found.Count == 0)
        {
            return new InoToolResult($"No files match '{pattern}'.", FilesCard("Files (0 item(s))", "Workspace and connected storages.", Id.Brain));
        }

        var lines = string.Join("\n", found.Take(Shown).Select(f => $"- {f.Name} ({f.Where} · {f.Reference}{(f.Size is { } size ? $" · {size:N0} bytes" : string.Empty)})"));
        var card = FilesCard($"Files ({found.Count} item(s))", string.Join(", ", found.Take(5).Select(f => f.Name)), Id.Brain);
        return new InoToolResult($"Found {found.Count} file(s); open one by the reference after the dot:\n{lines}", card);
    }

    public async Task<InoToolResult> Open(string path)
    {
        if (await ReadAsync(path) is not { } file) { return new InoToolResult($"No file found at '{path}'. Use files_find to look it up."); }
        var summary = Excerpt(file.Text) ?? $"File {file.Name} from {file.Where}";
        return new InoToolResult($"Opened {file.Name} ({file.Where} · {file.Reference}).", FileCard(file.Name, file.Reference, summary, Id.Brain));
    }

    public async Task<InoToolResult> Summarize(string path)
    {
        if (await ReadAsync(path) is not { } read || string.IsNullOrWhiteSpace(read.Text))
        {
            return new InoToolResult($"No readable text found for '{path}'.");
        }

        var lines = read.Text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        var excerpt = string.Join("\n", lines.Take(6).Select(l => $"> {l}"));
        return new InoToolResult($"{read.Name} ({read.Reference}): {lines.Length} non-empty line(s), {read.Text.Length} chars.\n{excerpt}", FileCard(read.Name, read.Reference, Excerpt(read.Text)!, Id.Brain));
    }

    public async Task<InoToolResult> Write(string name, string content)
    {
        if (InoFileWriteRules.Check(name, content) is { } broken) { return new InoToolResult(broken); }
        if (operations is null) { throw new InvalidOperationException("Durable operations are not available in this host."); }
        if (broker is null) { throw new InvalidOperationException("No storage is connected in this brain."); }

        var root = await ResolveWritableRootAsync();
        var conversation = Context.Caller?.Conversation ?? string.Empty;
        var plan = WritePlan.WriteFile(root.Id, name, Encoding.UTF8.GetBytes(content ?? string.Empty), ConflictPolicy.Fail) with { RequiresPerson = true };
        await Context.Wires.EnsureBrainWide(typeof(OperationDone), typeof(ConversationChanged));
        var operation = await operations.Start(plan, CancellationToken.None);
        var write = new InoFileWrite(operation.Id.Value, conversation, name, root.Name);
        await Save(State with { Writes = [.. State.Writes.TakeLast(KeptWrites - 1), write] }, new InoFileWriteRequested(write.Operation, conversation, name));
        return new InoToolResult($"Asked the owner to approve creating {name} in {root.Name}. Nothing is written until they approve; the result will be posted here.");
    }

    [DigitalBrain.Neurons.On]
    public async Task OnOperationDone(OperationDone done)
    {
        if (InoFileWriteReports.Settle(State, done) is not { } settled) { return; }
        await Save(settled.Next, new InoFileWriteReported(done.Operation.Value, settled.Outcome));
        await Report();
    }

    [DigitalBrain.Neurons.On]
    public Task OnConversationChanged(ConversationChanged changed) => changed is null ? Task.CompletedTask : Report();

    private async Task<List<(string Reference, string Name, string Where, long? Size)>> CollectMatchesAsync(string? text)
    {
        var found = new List<(string Reference, string Name, string Where, long? Size)>();
        foreach (var (path, item) in await Workspace.Search(text)) { found.Add((path, item.Name, "workspace", item.Size)); }
        if (text is null) { return found; }

        var workspaceKey = BrainWorkspaceFiles.ConnectionKey(Id.Brain);
        foreach (var connection in await Broker.ResolveAll<IStorage>(Id.Brain, CancellationToken.None))
        {
            if (connection.ConnectionKey == workspaceKey) { continue; }
            try
            {
                var page = await connection.Capability.Search(new SearchQuery(text), CancellationToken.None);
                found.AddRange(page.Items.Where(item => item.Kind == ItemKind.File)
                    .Select(item => (Elsewhere + connection.ConnectionKey + "#" + item.Id.Value, item.Name, connection.Label, item.Size)));
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                LogSearchFailed(logger, error, connection.ConnectionKey);
            }
        }
        return found;
    }

    private async Task<(string Name, string Reference, string Where, string? Text)?> ReadAsync(string reference)
    {
        if (string.IsNullOrWhiteSpace(reference)) { return null; }
        var trimmed = reference.Trim();
        var hash = trimmed.IndexOf('#', StringComparison.Ordinal);
        if (trimmed.StartsWith(Elsewhere, StringComparison.Ordinal) && hash > Elsewhere.Length)
        {
            return await ReadExternalAsync(trimmed, trimmed[Elsewhere.Length..hash], trimmed[(hash + 1)..]);
        }

        string relative;
        try { relative = BrainWorkspaceFiles.Normalize(trimmed); }
        catch (ArgumentException) { return null; }
        if (relative.Length == 0 || await Workspace.Read(relative) is not { } bytes) { return null; }
        return (relative[(relative.LastIndexOf('/') + 1)..], relative, "workspace", DecodeUtf8(bytes));
    }

    private async Task<(string Name, string Reference, string Where, string? Text)?> ReadExternalAsync(string reference, string key, string rawId)
    {
        var connection = (await Broker.ResolveAll<IStorage>(Id.Brain, CancellationToken.None)).FirstOrDefault(item => item.ConnectionKey == key);
        if (connection is null) { return null; }
        try
        {
            var id = new ItemId(rawId);
            var item = await connection.Capability.Stat(id, CancellationToken.None);
            if (item.Kind != ItemKind.File) { return null; }
            var content = await connection.Capability.Read(id, new ByteRange(0, BrainWorkspaceFiles.MaxReadBytes), CancellationToken.None);
            return (item.Name, reference, connection.Label, DecodeUtf8(content.Bytes.Span));
        }
        catch (StorageException error)
        {
            LogReferenceReadFailed(logger, error, reference);
            return null;
        }
    }

    private async Task<Item> ResolveWritableRootAsync()
    {
        var connections = await Broker.ResolveAll<IStorage>(Id.Brain, CancellationToken.None);
        var diskKey = LocalDiskKey(Id.Brain);
        var disk = connections.FirstOrDefault(item => string.Equals(item.ConnectionKey, diskKey, StringComparison.Ordinal))?.Capability
            ?? throw new InvalidOperationException("The local disk is not connected in this brain.");
        return InoFileWriteRules.Target(await disk.Roots())
            ?? throw new InvalidOperationException("No writable local folder is allowed. Allow one in Files first.");
    }

    private async Task Report()
    {
        foreach (var write in InoFileWriteReports.Unposted(State))
        {
            try
            {
                var conversationKey = InoFileWriteReports.ConversationKey(Id.Brain.Value, write.Conversation);
                await Context.Get<IConversation>(new NeuronId(Id.Brain, IConversation.Type, conversationKey)).Post(write.Outcome!, "file/" + write.Operation);
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                LogOutcomePostFailed(logger, error, write.Operation, write.Conversation);
                continue;
            }
            await Save(State with { Writes = [.. State.Writes.Where(item => item.Operation != write.Operation)] }, new InoFileWriteReported(write.Operation, "posted"));
        }
    }

    private static string? DecodeUtf8(ReadOnlySpan<byte> bytes) => bytes.Contains((byte)0) ? null : Encoding.UTF8.GetString(bytes);
    private static string? Excerpt(string? text) => string.IsNullOrWhiteSpace(text) ? null : text.Length <= 180 ? text : text[..180] + "…";
    private static InoCard FileCard(string name, string reference, string summary, BrainId brain)
        => new($"file-{name}", "file", name, summary, reference, "ready", $"neuron://{Host.Primitives.AppRef.Of(brain, "ino").Key}#file-{name}");
    private static InoCard FilesCard(string title, string summary, BrainId brain)
        => new("files-find", "file", title, summary, $"neuron://{Host.Primitives.AppRef.Of(brain, "files").Key}", "ready", $"neuron://{Host.Primitives.AppRef.Of(brain, "ino").Key}#files-find");

    [LoggerMessage(Level = LogLevel.Warning, Message = "Searching {Connection} for Ino's files_find failed.")]
    private static partial void LogSearchFailed(ILogger logger, Exception error, string connection);

    [LoggerMessage(Level = LogLevel.Information, Message = "Ino's file reference {Reference} could not be read.")]
    private static partial void LogReferenceReadFailed(ILogger logger, Exception error, string reference);

    [LoggerMessage(Level = LogLevel.Warning, Message = "Posting the outcome of file operation {Operation} into {Conversation} failed; it stays pending.")]
    private static partial void LogOutcomePostFailed(ILogger logger, Exception error, string operation, string conversation);
}
