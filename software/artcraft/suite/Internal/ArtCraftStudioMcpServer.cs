using System.Text.Json;
using System.Text.Json.Nodes;
using ArtCraft.Software.Suite.Contracts;
using IntoChat.Sdk.Tools;
using Microsoft.Extensions.Options;

namespace ArtCraft.Software.Suite.Internal;

/// <summary>
/// One ArtCraft studio as an MCP server: its upstream engine when one is configured, otherwise the studio window itself,
/// opened on demand. Tool names follow the studios' own <c>*-cli mcp</c> servers.
/// </summary>
internal sealed class ArtCraftStudioMcpServer(
    ArtCraftStudioDescriptor studio,
    INeuronProxies neurons,
    IOptions<ArtCraftOptions> options,
    TimeProvider clock) : ISoftwareMcpServer
{
    private const int DefaultCommandLimit = 100;
    private const string PngSignature = "iVBORw0KGgo";
    private const string NoArguments = """{"type":"object","properties":{}}""";

    private static readonly TimeSpan OpenBudget = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan LoadBudget = TimeSpan.FromSeconds(45);
    private static readonly TimeSpan LoadPoll = TimeSpan.FromMilliseconds(250);
    private static readonly TimeSpan CallBudget = TimeSpan.FromSeconds(90);

    private readonly ToolDescriptor[] _tools =
    [
        new("list_commands", "List commands", $"Search the commands {studio.Title} can run, with their parameters. Use it to find the id for run_command.",
            """{"type":"object","properties":{"filter":{"type":"string","description":"Text to find in a command's id, label or menu"},"limit":{"type":"integer","minimum":1,"description":"Most commands to return (default 100)"}}}""", ReadOnly: true),
        new("run_command", "Run command", $"Run any {studio.Title} command on the open document.",
            """{"type":"object","properties":{"command":{"type":"string","description":"Command id from list_commands"},"params":{"type":"object","description":"The command's parameters"}},"required":["command"]}""", ReadOnly: false),
        new("inspect_document", "Inspect document", $"Describe the document open in {studio.Title}.", NoArguments, ReadOnly: true),
        new("screenshot", "Screenshot", $"See the {studio.Title} window as a PNG image.", NoArguments, ReadOnly: true),
        new("request", "Studio request", $"Call any other method of {studio.Title}'s control protocol (such as node.get).",
            """{"type":"object","properties":{"method":{"type":"string"},"params":{"type":"object"}},"required":["method"]}""", ReadOnly: false),
        new("open_file", "Open file", $"Open a file in {studio.Title}. The folder must be one the owner has shared with IntoChat.",
            """{"type":"object","properties":{"path":{"type":"string","description":"File path"}},"required":["path"]}""", ReadOnly: false),
        new("save_file", "Save file", "Save the open document, or save it to a new path.",
            """{"type":"object","properties":{"path":{"type":"string","description":"New file path; leave out to save the open file"}}}""", ReadOnly: false),
    ];

    public string Name => studio.Id;

    public string Title => studio.Title;

    public async Task<IReadOnlyList<ToolDescriptor>> ListToolsAsync(BrainId brain, CancellationToken ct = default)
        => options.Value.ResolveMcpUrl(studio.Id) is { } url
            ? (await (await ConnectUpstreamAsync(brain, url, reconnect: false, ct).ConfigureAwait(false)).Tools(ct).ConfigureAwait(false)).Tools
            : _tools;

    public async Task<ToolResult> CallToolAsync(BrainId brain, string tool, string argumentsJson = "{}", CancellationToken ct = default)
    {
        try
        {
            if (options.Value.ResolveMcpUrl(studio.Id) is { } url)
            {
                return await CallUpstreamAsync(brain, url, tool, argumentsJson, ct).ConfigureAwait(false);
            }

            var arguments = JsonNode.Parse(string.IsNullOrWhiteSpace(argumentsJson) ? "{}" : argumentsJson) as JsonObject
                ?? throw new ArgumentException("Tool arguments must be a JSON object.");
            var window = neurons.Get<IWebViewBridge>(new NeuronId(brain, IWebViewBridge.TypeName, IWebViewBridge.DefaultKey));
            return tool switch
            {
                "list_commands" => Text(SelectCommands(await AskAsync(window, "commands", "{}", ct).ConfigureAwait(false), arguments)),
                "run_command" => Text(await AskAsync(window, "execute", CommandOf(arguments), ct).ConfigureAwait(false)),
                "inspect_document" => Text(await AskAsync(window, "docInspect", "{}", ct).ConfigureAwait(false)),
                "screenshot" => Image(await AskAsync(window, "screenshot", "{}", ct).ConfigureAwait(false)),
                "request" => Text(await AskAsync(window, Required(arguments, "method"), ParamsOf(arguments).ToJsonString(), ct).ConfigureAwait(false)),
                "open_file" => await OpenFileAsync(window, Required(arguments, "path"), ct).ConfigureAwait(false),
                "save_file" => await SaveFileAsync(window, Optional(arguments, "path"), ct).ConfigureAwait(false),
                _ => throw new ArgumentException($"{studio.Title} has no tool '{tool}'. It has: {string.Join(", ", _tools.Select(static t => t.Name))}."),
            };
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or JsonException or TimeoutException)
        {
            return new ToolResult(true, error.Message, []);
        }
    }

    private Task<string> AskAsync(IWebViewBridge window, string method, string paramsJson, CancellationToken ct)
        => WhenLoadedAsync(window, () => window.InvokeDomToolAsync(studio.Id, method, paramsJson, CallBudget, ct), ct);

    private async Task<ToolResult> OpenFileAsync(IWebViewBridge window, string path, CancellationToken ct)
    {
        await window.OpenStudioWindowAsync($"{studio.Id}?doc={Uri.EscapeDataString(path)}", ct).ConfigureAwait(false);
        await RequireWindowAsync(window, ct).ConfigureAwait(false);
        return Text($"Asked {studio.Title} to open {path}. Use inspect_document to see it once it has loaded.");
    }

    private async Task<ToolResult> SaveFileAsync(IWebViewBridge window, string? path, CancellationToken ct)
    {
        var saved = await WhenLoadedAsync(window, () => window.SaveActiveDocumentAsync(studio.Id, path, CallBudget, ct), ct).ConfigureAwait(false);
        return new ToolResult(
            !saved.Succeeded,
            saved.Succeeded ? $"Saved {saved.BytesWritten} bytes to {saved.FilePath}." : $"{studio.Title} did not save the document.",
            []);
    }

    private async Task<T> WhenLoadedAsync<T>(IWebViewBridge window, Func<Task<T>> ask, CancellationToken ct)
    {
        if (!await window.HasActiveSessionAsync(studio.Id, ct).ConfigureAwait(false))
        {
            await window.OpenStudioWindowAsync(studio.Id, ct).ConfigureAwait(false);
            await RequireWindowAsync(window, ct).ConfigureAwait(false);
        }

        // The window connects before the studio inside it has finished loading, and host.html says so in these words.
        var started = clock.GetTimestamp();
        while (true)
        {
            try
            {
                return await ask().ConfigureAwait(false);
            }
            catch (InvalidOperationException error) when (
                error.Message.EndsWith("is not available.", StringComparison.Ordinal) && clock.GetElapsedTime(started) < LoadBudget)
            {
                await Task.Delay(LoadPoll, clock, ct).ConfigureAwait(false);
            }
        }
    }

    private async Task RequireWindowAsync(IWebViewBridge window, CancellationToken ct)
    {
        if (!await window.WaitForReadyAsync(studio.Id, OpenBudget, ct).ConfigureAwait(false))
        {
            throw new InvalidOperationException($"{studio.Title} did not answer. Its tools run in its window, so either the IntoChat app is not open on this computer, or this version of {studio.Title} cannot be controlled yet.");
        }
    }

    private async Task<ToolResult> CallUpstreamAsync(BrainId brain, string url, string tool, string argumentsJson, CancellationToken ct)
    {
        var upstream = await ConnectUpstreamAsync(brain, url, reconnect: false, ct).ConfigureAwait(false);
        try
        {
            return await upstream.Run(tool, argumentsJson, ct).ConfigureAwait(false);
        }
        catch (Exception error) when (error is HttpRequestException or IOException or InvalidOperationException)
        {
            upstream = await ConnectUpstreamAsync(brain, url, reconnect: true, ct).ConfigureAwait(false);
            return await upstream.Run(tool, argumentsJson, ct).ConfigureAwait(false);
        }
    }

    private async Task<IMcpToolConnection> ConnectUpstreamAsync(BrainId brain, string url, bool reconnect, CancellationToken ct)
    {
        var upstream = neurons.Get<IMcpToolConnection>(IMcpToolConnection.NeuronIdOf(brain, studio.Id));
        if (reconnect
            || await upstream.ReadState(ct).ConfigureAwait(false) is not { Connected: true } state
            || !string.Equals(state.Url, url, StringComparison.Ordinal))
        {
            _ = await upstream.ConnectServer(new McpConnectionConfig(url, studio.Title, ConfirmationMode: McpConfirmationMode.None), ct).ConfigureAwait(false);
        }

        return upstream;
    }

    private static string SelectCommands(string commandsJson, JsonObject arguments)
    {
        var reply = JsonNode.Parse(commandsJson);
        if ((reply as JsonObject)?["commands"] is JsonArray wrapped)
        {
            reply = wrapped;
        }

        if (reply is not JsonArray all)
        {
            return commandsJson;
        }

        var filter = Optional(arguments, "filter");
        var limit = arguments["limit"] is JsonValue asked && asked.TryGetValue<int>(out var most) && most > 0 ? most : DefaultCommandLimit;
        var matched = all.Where(command => filter is null || Mentions(command, filter)).ToArray();
        return new JsonObject
        {
            ["total"] = all.Count,
            ["matched"] = matched.Length,
            ["commands"] = new JsonArray([.. matched.Take(limit).Select(static command => command?.DeepClone())]),
        }.ToJsonString();
    }

    private static bool Mentions(JsonNode? command, string filter)
        => command is JsonObject fields
            ? new[] { "id", "label", "menu" }.Any(name => fields[name]?.ToString().Contains(filter, StringComparison.OrdinalIgnoreCase) == true)
            : command?.ToString().Contains(filter, StringComparison.OrdinalIgnoreCase) == true;

    private static string CommandOf(JsonObject arguments)
        => new JsonObject { ["command"] = Required(arguments, "command"), ["params"] = ParamsOf(arguments) }.ToJsonString();

    private static JsonNode ParamsOf(JsonObject arguments)
        => arguments["params"] is JsonObject given ? given.DeepClone() : new JsonObject();

    private static string Required(JsonObject arguments, string name)
        => Optional(arguments, name) ?? throw new ArgumentException($"'{name}' is required.");

    private static string? Optional(JsonObject arguments, string name)
        => arguments[name] is JsonValue value && value.TryGetValue<string>(out var text) && !string.IsNullOrWhiteSpace(text) ? text.Trim() : null;

    private static ToolResult Text(string text) => new(false, text, []);

    private static ToolResult Image(string reply)
        => FindPng(JsonNode.Parse(reply)) is { } png
            ? new ToolResult(false, string.Empty, [new ToolBlob("image/png", png)])
            : throw new InvalidOperationException("The studio answered without an image.");

    private static string? FindPng(JsonNode? node) => node switch
    {
        JsonObject fields => fields.Select(static field => FindPng(field.Value)).FirstOrDefault(static png => png is not null),
        JsonValue value when value.TryGetValue<string>(out var text) => text[(text.IndexOf(',', StringComparison.Ordinal) + 1)..] is var png
            && png.StartsWith(PngSignature, StringComparison.Ordinal) ? png : null,
        _ => null,
    };
}
