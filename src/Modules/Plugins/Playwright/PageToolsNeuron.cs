using System.Text.Json;
using System.Text.RegularExpressions;
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.State;
using IntoChat.OS.Modules.Plugins;
using IntoChat.OS.Modules.Tools;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;

namespace IntoChat.OS.Modules.Microsoft.Playwright;

[ExportableState]
internal sealed class PageToolsStore
{
    public PageToolsState? State { get; set; }
}

[Neuron("playwright.page-tools", State = "playwright.page-tools")]
internal sealed partial class PageToolsNeuron(
    ILogger<PageToolsNeuron>? logger = null,
    TimeProvider? timeProvider = null) : Neuron<PageToolsStore>, IPageTools
{
    private const int RenderingBudgetMs = 15_000;
    private readonly ILogger _logger = (ILogger?)logger ?? NullLogger<PageToolsNeuron>.Instance;
    private readonly TimeProvider _timeProvider = timeProvider ?? TimeProvider.System;

    private static readonly ToolDescriptor[] Descriptors =
    [
        new("commands", "List commands", "List the app's commands with their ids, labels and parameter docs; filter narrows by id substring.",
            """{"type":"object","properties":{"filter":{"type":"string"}}}""", true),
        new("execute", "Execute a command", "Run one app command by id with its parameters object, exactly as a menu or button would.",
            """{"type":"object","properties":{"command":{"type":"string"},"params":{"type":"object"}},"required":["command"]}""", false),
        new("request", "Control request", "Call a control method of the app (ui.inspect, ui.click, ui.key, ui.menu.invoke, ...).",
            """{"type":"object","properties":{"method":{"type":"string"},"params":{"type":"object"}},"required":["method"]}""", false),
    ];

    private string BrainId => Id.Brain.Value;

    public async Task<PageToolsState> Configure(PageToolsSpec spec, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(spec);
        ArgumentException.ThrowIfNullOrWhiteSpace(spec.Title);
        if (!ApiName().IsMatch(spec.Api)) { throw new ArgumentException($"'{spec.Api}' is not a JavaScript identifier.", nameof(spec)); }
        var isLoopbackDriver = IsLoopbackDriver(spec.Driver);
        if (!isLoopbackDriver && !spec.Driver.StartsWith(BrainId + "/", StringComparison.Ordinal))
        {
            throw new UnauthorizedAccessException($"The driver '{spec.Driver}' is not in brain '{BrainId}'.");
        }
        var state = new PageToolsState(spec.Title, spec.Driver, spec.Api, true);
        await Save(new PageToolsStore { State = state }, new PageToolsChanged(state));
        return state;
    }

    public Task<PageToolsState> Read() => Task.FromResult(State.State ?? new PageToolsState("", "", "", false));

    public Task<ToolSet> Tools(CancellationToken ct = default)
        => Task.FromResult(State.State is { Configured: true } state ? new ToolSet(state.Title, [.. Descriptors]) : new ToolSet("", []));

    public async Task<ToolResult> Run(string tool, string arguments, CancellationToken ct = default)
    {
        var state = State.State is { Configured: true } configured ? configured
            : throw new InvalidOperationException("The page tools are not configured.");
        using var document = Arguments(arguments);
        var input = document.RootElement;
        string json;
        try
        {
            json = await InvokePageOrLoopbackAsync(state, tool, input, ct);
        }
        catch (Exception error) when (error.Message.Contains("page not rendering", StringComparison.Ordinal))
        {
            WarnPageToolHidden(_logger, error);
            return new ToolResult(true, "page not rendering: open the app's window", []);
        }
        if (tool == "commands" && input.TryGetProperty("filter", out var filter) && filter.GetString() is { Length: > 0 } text)
        {
            json = Filter(json, text);
        }
        return new ToolResult(false, json, []);
    }

    private Task<string> InvokePageOrLoopbackAsync(PageToolsState state, string tool, JsonElement input, CancellationToken ct)
    {
        if (IsLoopbackDriver(state.Driver) || StudioLoopbackWebViewRpc.HasActiveSession(BrainId, state.Api))
        {
            var target = tool switch
            {
                "commands" => "engine.commands",
                "execute" => Required(input, "command"),
                "request" => Required(input, "method"),
                _ => throw new ArgumentException($"Unknown page tool '{tool}'.", nameof(tool)),
            };
            return StudioLoopbackWebViewRpc.InvokeAsync(
                BrainId, state.Api, tool, target, Params(input), TimeSpan.FromMilliseconds(RenderingBudgetMs), _timeProvider, ct);
        }

        var expression = $"Promise.race([{BuildCall(state.Api, tool, input)}, new Promise((_, reject) => setTimeout(() => reject(new Error('page not rendering')), {RenderingBudgetMs}))])";
        return Brain.Get<IPlaywright>(state.Driver[(BrainId.Length + 1)..]).Evaluate(expression, ct);
    }

    private static bool IsLoopbackDriver(string? driver)
        => string.IsNullOrWhiteSpace(driver)
            || driver.StartsWith("loopback", StringComparison.OrdinalIgnoreCase)
            || driver.StartsWith("webview", StringComparison.OrdinalIgnoreCase);

    private static string BuildCall(string api, string tool, JsonElement input) => tool switch
    {
        "commands" => $"window.{api}.request('engine.commands', {{}})",
        "execute" => $"window.{api}.execute({Json(Required(input, "command"))}, {Params(input)})",
        "request" => $"window.{api}.request({Json(Required(input, "method"))}, {Params(input)})",
        _ => throw new ArgumentException($"Unknown page tool '{tool}'.", nameof(tool)),
    };

    private static JsonDocument Arguments(string arguments)
    {
        try
        {
            var document = JsonDocument.Parse(string.IsNullOrWhiteSpace(arguments) ? "{}" : arguments);
            if (document.RootElement.ValueKind == JsonValueKind.Object) { return document; }
            document.Dispose();
        }
        catch (JsonException error) { throw new ArgumentException("arguments must be a JSON object.", nameof(arguments), error); }
        throw new ArgumentException("arguments must be a JSON object.", nameof(arguments));
    }

    private static string Required(JsonElement input, string name)
        => input.TryGetProperty(name, out var value) && value.GetString() is { Length: > 0 } text ? text
            : throw new ArgumentException($"'{name}' is required.");

    private static string Params(JsonElement input)
        => input.TryGetProperty("params", out var value) && value.ValueKind == JsonValueKind.Object ? value.GetRawText() : "{}";

    private static string Json(string value) => JsonSerializer.Serialize(value, PluginsPascalJsonContext.Default.String);

    private static string Filter(string json, string text)
    {
        using var document = JsonDocument.Parse(json);
        var list = document.RootElement.ValueKind == JsonValueKind.Array ? document.RootElement
            : document.RootElement.TryGetProperty("commands", out var commands) ? commands : default;
        if (list.ValueKind != JsonValueKind.Array) { return json; }
        return JsonSerializer.Serialize(
            list.EnumerateArray().Where(item => item.TryGetProperty("id", out var id) && id.GetString()?.Contains(text, StringComparison.OrdinalIgnoreCase) == true).ToArray(),
            PluginsPascalJsonContext.Default.JsonElementArray);
    }

    [GeneratedRegex("^[A-Za-z_][A-Za-z0-9_]*$")]
    private static partial Regex ApiName();

    [LoggerMessage(Level = LogLevel.Warning, Message = "Running Playwright page tool while page is hidden.")]
    private static partial void WarnPageToolHidden(ILogger logger, Exception exception);
}
