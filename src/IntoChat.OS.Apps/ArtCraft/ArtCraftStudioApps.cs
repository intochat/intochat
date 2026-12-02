/*
# ArtCraft Suite Apps
Role: Default
Shipped: true
Operations: open, edit, run-command, switch-mode

Unified, catalog-driven implementation for the getartcraft.com (storytold) open-source Rust creative and productivity suite:
- ArtCraft, VectorCraft, LightCraft, EffectCraft, DesignCraft, PdfCraft, WordCraft, SoundCraft, DeckCraft, CADCraft, GridCraft, FigCraft, TextureCraft, MaterialCraft, SolidCraft.
Each app runs its commands through the ArtCraft engine (apps.artcraft-engine) on the studio's MCP server
(IArtCraftStudio + IMcpServer at {brain}/mcp/{appId}), and shows either its own native canvas (mcp) or the studio's
interactive WASM Web UI page (wasm-ui).
*/
using System.Text.Json.Serialization;
using DigitalBrain;
using DigitalBrain.Contracts;
using DigitalBrain.Neurons;
using DigitalBrain.Rules;
using DigitalBrain.UI;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.ArtCraft;
using IntoChat.OS.Modules.Mcp;
using IntoChat.OS.UI;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using static IntoChat.OS.UI.Kit;

namespace IntoChat.OS.Apps.ArtCraft;

[Signal("artcraft.studio.open")]
public sealed record ArtCraftStudioAppOpen(string? Document = null, string? Mode = null) : Signal;

[Signal("artcraft.studio.edit")]
public sealed record ArtCraftStudioAppEdit(string? Prompt = null, string? Document = null, string? Mode = null) : Signal;

[Signal("artcraft.studio.run-command")]
public sealed record ArtCraftStudioAppRunCommand(string? CommandId = null, string? ParametersJson = null, string? Document = null, string? Mode = null) : Signal;

[Signal("artcraft.studio.switch-mode")]
public sealed record ArtCraftStudioAppSwitchMode(string? Mode = null) : Signal;

public sealed record ArtCraftStudioAppState(
    string AppId,
    string ExecutionMode,
    string ActiveDocument,
    string OutputDocument,
    string LastCommandId,
    string LastCommandTitle,
    string Status,
    string[] LayersOrTracks,
    string? WebUrl,
    string McpEndpointUri)
{
    public ArtCraftStudioAppState() : this(
        "artcraft", "wasm-ui", "/work/project.craft", "/work/project.export.png", "suite.inspect",
        "Inspect ArtCraft Workspace",
        "ArtCraft WASM Studio ready.",
        ["ArtCraft Suite Hub · Ready"], "/artcraft/artcraft/index.html", "neuron://local/mcp/artcraft")
    { }

    [Invariant(ArtCraftStudioModes.Invariant), JsonIgnore]
    public bool ValidExecutionMode => ArtCraftStudioModes.IsValid(ExecutionMode);

    [Invariant("AppId and ActiveDocument are non-empty."), JsonIgnore]
    public bool NonEmptyIdentity => !string.IsNullOrWhiteSpace(AppId) && !string.IsNullOrWhiteSpace(ActiveDocument);

    public Decision<ArtCraftStudioAppState> SwitchExecutionMode([Sample("wasm-ui", "mcp", "native-linux")] string mode)
        => ArtCraftStudioModes.Switch(this, mode, static (state, next) => state with { ExecutionMode = next, Status = $"Switched execution backend to {next}." });

    [IgnoreExplore]
    public ArtCraftStudioAppState ApplyEngineOutcome(ArtCraftEngineResult result) => !result.IsValidCommand
        ? this with { ExecutionMode = result.ExecutionMode, LastCommandId = result.CommandId, LastCommandTitle = result.CommandTitle, Status = result.Summary }
        : this with
        {
            ExecutionMode = result.ExecutionMode,
            ActiveDocument = result.InputDocument,
            OutputDocument = result.OutputDocument,
            LastCommandId = result.CommandId,
            LastCommandTitle = result.CommandTitle,
            Status = result.Summary,
            LayersOrTracks = result.LayersOrTracks,
        };

    public static ArtCraftStudioAppState For(string appId, string? executionMode = null)
    {
        var d = ArtCraftCatalog.Get(appId);
        var mode = string.IsNullOrWhiteSpace(executionMode) ? ArtCraftEngineRunner.WasmUiMode : ArtCraftEngineRunner.NormalizeMode(executionMode);
        return new(
            d.Id, mode, d.DefaultDocument, d.DefaultOutputDocument, d.DefaultCommandId, $"Ready · {d.Title}",
            mode == ArtCraftEngineRunner.WasmUiMode ? $"{d.Title} WASM Studio ready." : $"{d.Title} MCP server not connected.",
            d.DefaultLayersOrTracks, d.StaticWebPath, $"neuron://local/mcp/{d.Id}");
    }
}

// The studios' one execution-mode rule. mcp runs commands and shows the native canvas; wasm-ui shows the studio's page and still
// sends its commands to MCP. A stored mode outside the two (the retired native-linux) reads as mcp and is never rewritten.
public static class ArtCraftStudioModes
{
    public const string Invariant = "ExecutionMode is wasm-ui or mcp.";

    public static bool IsValid(string? mode) => mode is ArtCraftEngineRunner.McpMode or ArtCraftEngineRunner.WasmUiMode;

    public static Rule Supported(string? mode) => Decision.Rule(
        "invalid_execution_mode",
        mode,
        static m => !IsValid(m?.Trim().ToLowerInvariant()),
        "Execution mode must be wasm-ui or mcp.");

    public static Decision<TState> Switch<TState>(TState state, string mode, Func<TState, string, TState> switched)
        where TState : class
    {
        if (Decision.Check("switch-mode", Supported(mode)) is { } refusal) { return refusal; }
        return Decision.Accept(switched(state, mode.Trim().ToLowerInvariant()));
    }
}

internal static class ArtCraftConsoleLog
{
    internal static readonly ILogger Instance = IntoChat.OS.Host.Logging.OsConsoleLog.For(typeof(ArtCraftStudioAppOpen));
}

public abstract class ArtCraftStudioAppCore<TState>(string appId, ILogger? logger = null) : AggregateScreen<TState>
    where TState : class, new()
{
    private readonly ILogger _appLogger = logger ?? ArtCraftConsoleLog.Instance;

    private T? OptionalNeuron<T>(string key) where T : class
    {
        var type = DefaultNeuronTypeAttribute.Of(typeof(T));
        return type is not null && Context.ClassOf(type) is not null ? Brain.Get<T>(key) : null;
    }

    private IArtCraftStudio? Studio => OptionalNeuron<IArtCraftStudio>(IArtCraftStudio.StudioKey);
    private IArtCraftEngine? Engine => OptionalNeuron<IArtCraftEngine>("apps/artcraft-engine");
    private IUserSettings? UserSettings => OptionalNeuron<IUserSettings>("settings");
    // The brain's workspace files: the document a studio opens is a workspace file when there is one.
    private IWorkspaceFiles? WorkspaceFiles => OptionalNeuron<IWorkspaceFiles>(WorkspaceFilesDefaults.Key);

    private ILogger AppLogger => _appLogger;

    public new TState State => base.State;
    public View Render() => PreviewView(State);
    public ArtCraftAppDescriptor Descriptor { get; } = ArtCraftCatalog.Get(appId);
    protected virtual string ActiveDocumentLabel => "Active";
    protected override string Title => Descriptor.Title;

    protected async Task<(string Mode, string Document, string? WebUrl, string McpUri, string Status)> ResolveOpenSessionCoreAsync(
        string? requestedDocument, string? requestedMode, string currentMode, string currentDocument, string? currentWebUrl, string currentMcpUri)
    {
        var mode = NormalizeModeOrCurrent(requestedMode, currentMode);
        var doc = NormalizeTextOrCurrent(requestedDocument, currentDocument);
        var webUrl = currentWebUrl;
        var mcpUri = currentMcpUri;
        doc = await ResolveWorkspaceDocumentAsync(doc, explicitly: !string.IsNullOrWhiteSpace(requestedDocument));

        var connected = false;
        if (Studio is { } studio)
        {
            try
            {
                var session = await studio.Open(Descriptor.Id);
                mcpUri = session.McpKey;
                webUrl = session.WebUrl ?? webUrl;
                connected = true;
            }
            catch (Exception error) when (error is not OperationCanceledException)
            {
                AppLogger.LogDebug(error, "ArtCraftStudioNeuron MCP endpoint is optional when opening {App} in local/headless mode.", Descriptor.Title);
            }
        }

        var status = connected
            ? $"{Descriptor.Title} tools connected ({FormatModeLabel(mode)}) · {ActiveDocumentLabel}: {doc}"
            : $"{Descriptor.Title} MCP server not connected ({FormatModeLabel(mode)}) · {ActiveDocumentLabel}: {doc}";
        return (mode, doc, webUrl, mcpUri, status);
    }

    // The document as the workspace file it names; for the studio's default document that is not there, the first workspace
    // file the studio opens (by its extensions). Without a workspace, or on a failure, the document as it was asked for.
    private async Task<string> ResolveWorkspaceDocumentAsync(string doc, bool explicitly)
    {
        if (WorkspaceFiles is not { } files) { return doc; }
        try
        {
            if (await files.Find(doc) is { IsFolder: false } found) { return found.Path; }
            if (explicitly || !string.Equals(doc, Descriptor.DefaultDocument, StringComparison.OrdinalIgnoreCase)) { return doc; }
            var match = (await files.List("")).FirstOrDefault(file => !file.IsFolder
                && Descriptor.SupportedExtensions.Any(extension => file.Name.EndsWith(extension, StringComparison.OrdinalIgnoreCase)));
            return match?.Path ?? doc;
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            AppLogger.LogDebug(error, "The workspace is optional when opening {App}.", Descriptor.Title);
            return doc;
        }
    }

    // The one door: the engine neuron, admitted by the grant filter, runs every command (and reaches the workspace itself). A
    // refusal or a failure there is the result the screen shows; nothing runs around it.
    protected async Task<ArtCraftEngineResult> ExecuteStudioCommandAsync(
        string instructionOrCommand, string? explicitParamsJson, string targetDoc, string mode)
    {
        var normalized = ArtCraftEngineRunner.NormalizeMode(mode);
        if (Engine is not { } engine)
        {
            return NotRun(instructionOrCommand, targetDoc, normalized, $"The ArtCraft engine is not available to {Descriptor.Title}.");
        }

        try { return await engine.Execute(Descriptor.Id, instructionOrCommand, explicitParamsJson, targetDoc, normalized); }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            AppLogger.LogWarning(error, "The ArtCraft engine did not run {App} command {Command}.", Descriptor.Title, instructionOrCommand);
            return NotRun(instructionOrCommand, targetDoc, normalized, $"The ArtCraft engine did not run '{instructionOrCommand}': {error.Message}");
        }
    }

    private ArtCraftEngineResult NotRun(string command, string targetDoc, string mode, string summary) => new(
        Descriptor.Id, mode, command, Descriptor.Title, "{}", targetDoc, string.Empty, summary, string.Empty, [], IsValidCommand: false);

    // The two mode buttons every studio shows, with the active (normalized) mode highlighted.
    protected static Node[] ModeButtons<TSwitch>(string executionMode, Func<string, TSwitch> switchTo)
        where TSwitch : Signal
    {
        var mode = ArtCraftEngineRunner.NormalizeMode(executionMode);
        return
        [
            (mode == ArtCraftEngineRunner.McpMode ? Button("MCP") : GhostButton("MCP")).Key("mode-mcp").Small().Sends(switchTo(ArtCraftEngineRunner.McpMode)),
            (mode == ArtCraftEngineRunner.WasmUiMode ? Button("WASM") : GhostButton("WASM")).Key("mode-wasm-ui").Small().Sends(switchTo(ArtCraftEngineRunner.WasmUiMode)),
        ];
    }

    protected Node RenderStudioShell(
        string status, string activeDoc, string outputDoc, string? webUrl, string executionMode,
        string itemsTitle, IReadOnlyList<string> items, Node?[]? headerActions = null, Node?[]? inspectorExtras = null,
        Node? nativeCanvas = null, string? mcpUri = null)
    {
        executionMode = ArtCraftEngineRunner.NormalizeMode(executionMode);
        var pillKind = executionMode == "wasm-ui" ? StatusKind.Working : StatusKind.Done;
        var toolbar = HeaderBar(Descriptor.Title, status, [StatusPill(pillKind, FormatModeLabel(executionMode)), .. headerActions ?? []]);

        var sidebar = VStack(Space.Md)[
            SectionHeader("Document"),
            Card(activeDoc, $"{ActiveDocumentLabel} -> {outputDoc}")[
                VStack(Space.Xs, [.. inspectorExtras ?? []])
            ],
            items.Count > 0 ? SectionHeader(itemsTitle, $"{items.Count} item(s)") : null,
            items.Count > 0
                ? Surface(SurfaceKind.Recessed, padding: Space.Sm)[VStack(Space.Xs, [.. items.Select(item => Text(item).Tabular().ToNode())])].ToNode()
                : null
        ];

        var effectiveWebUrl = ResolveEmbeddedWebUrl(webUrl);
        if (executionMode == "wasm-ui")
        {
            var wasmToolbar = HStack(
                Space.Xs,
                [
                    StatusPill(StatusKind.Working, $"{Descriptor.Title} · WASM"),
                    MutedText(activeDoc).Tabular().ToNode(),
                    FlexSpacer(),
                    .. headerActions ?? [],
                ]);

            var browser = WebBrowser(
                effectiveWebUrl,
                $"{Descriptor.Title} WASM Studio",
                $"{Descriptor.Id}-wasm",
                height: 920,
                executionMode: executionMode,
                automationName: $"{Descriptor.Title} WASM Studio",
                chrome: "frameless");

            return AppShell(
                $"{Descriptor.Id}-shell",
                sidebar: null,
                body: browser,
                toolbar: wasmToolbar,
                inspector: null,
                automationName: $"{Descriptor.Title} WASM Studio",
                edgeToEdge: true);
        }

        var body = nativeCanvas ?? BuildDefaultNativeCanvas(activeDoc, outputDoc, executionMode, itemsTitle, items, mcpUri);
        return AppShell($"{Descriptor.Id}-shell", sidebar: sidebar, body: body, toolbar: toolbar);
    }

    protected async Task<string> ResolvePreferredExecutionModeAsync(string fallback = ArtCraftEngineRunner.WasmUiMode)
    {
        try
        {
            if (UserSettings is { } settings)
            {
                var state = await settings.Read();
                if (!string.IsNullOrWhiteSpace(state.ArtCraftDefaultMode))
                {
                    return ArtCraftEngineRunner.NormalizeMode(state.ArtCraftDefaultMode);
                }
            }
        }
        catch (Exception error) when (error is not OperationCanceledException)
        {
            AppLogger.LogDebug(error, "Falling back to {Fallback} execution mode for {App}.", fallback, Descriptor.Title);
        }

        return ArtCraftEngineRunner.NormalizeMode(fallback);
    }

    protected string ResolveEmbeddedWebUrl(string? candidateUrl)
    {
        if (string.IsNullOrWhiteSpace(candidateUrl)) { return Descriptor.StaticWebPath; }
        var trimmed = candidateUrl.Trim();
        if (trimmed.StartsWith("http://localhost:180", StringComparison.OrdinalIgnoreCase)
            || trimmed.StartsWith("http://127.0.0.1:180", StringComparison.OrdinalIgnoreCase))
        {
            return Descriptor.StaticWebPath;
        }
        return trimmed;
    }

    protected static bool IsLegacyUnhostedWasmState(string? executionMode, string? webUrl)
        => string.Equals(executionMode, "wasm-ui", StringComparison.OrdinalIgnoreCase)
           && (string.IsNullOrWhiteSpace(webUrl)
               || webUrl.StartsWith("http://localhost:180", StringComparison.OrdinalIgnoreCase)
               || webUrl.StartsWith("http://127.0.0.1:180", StringComparison.OrdinalIgnoreCase));

    private Node BuildDefaultNativeCanvas(
        string activeDoc, string outputDoc, string executionMode, string itemsTitle, IReadOnlyList<string> items, string? mcpUri)
    {
        return VStack(Space.Md)[
            Grid(2, Space.Sm)[
                Metric("Active Document", activeDoc, Descriptor.Category, BadgeTone.Accent, Icons.FileText),
                Metric("Output Target", outputDoc, FormatModeLabel(executionMode), BadgeTone.Done, Icons.Sparkles)
            ],
            Surface(SurfaceKind.Elevated, "Studio Canvas", "Connect an ArtCraft MCP server in Settings to render previews and execute commands.")[
                MutedText($"{Descriptor.Title} · {activeDoc} -> {outputDoc}")
            ],
            !string.IsNullOrWhiteSpace(mcpUri)
                ? MutedText($"MCP Endpoint: {mcpUri} · Supported formats: {string.Join(", ", Descriptor.SupportedExtensions)}").Tabular().ToNode()
                : null,
            items.Count > 0
                ? Table(itemsTitle, ["#", "Item / Track"], [.. items.Select((item, idx) => (IReadOnlyList<string>)[$"{idx + 1}", item])])
                : null
        ];
    }

    protected string FormatModeLabel(string mode) => ArtCraftEngineRunner.NormalizeMode(mode) == ArtCraftEngineRunner.WasmUiMode
        ? "WASM Web UI"
        : $"MCP Server ({Descriptor.Id}-mcp)";

    protected static string NormalizeModeOrCurrent(string? requestedMode, string currentMode) =>
        ArtCraftEngineRunner.NormalizeMode(string.IsNullOrWhiteSpace(requestedMode) ? currentMode : requestedMode);

    protected static string NormalizeTextOrCurrent(string? requested, string fallback) =>
        string.IsNullOrWhiteSpace(requested) ? fallback : requested.Trim();
}

public abstract class ArtCraftStudioAppBase(string appId, ILogger? logger = null) : ArtCraftStudioAppCore<ArtCraftStudioAppState>(appId, logger)
{
    protected override async Task OnActivate(CancellationToken cancellationToken)
    {
        await base.OnActivate(cancellationToken);
        var preferredMode = await ResolvePreferredExecutionModeAsync();
        if (State.AppId != Descriptor.Id)
        {
            await Show(ArtCraftStudioAppState.For(Descriptor.Id, preferredMode));
            return;
        }

        if (string.IsNullOrWhiteSpace(State.WebUrl) || IsLegacyUnhostedWasmState(State.ExecutionMode, State.WebUrl))
        {
            await Show(State with
            {
                ExecutionMode = preferredMode,
                WebUrl = Descriptor.StaticWebPath,
                Status = $"{Descriptor.Title} studio ({FormatModeLabel(preferredMode)}) · Active: {State.ActiveDocument}",
            });
        }
    }

    protected static AppBundle CreateBundle<TApp>(string appId)
    {
        var d = ArtCraftCatalog.Get(appId);
        return AppBundle.FromScreen<TApp>(
            d.Id, "1.1.0",
            description: d.Description,
            operations:
            [
                new("open", $"Connect {d.Title} studio and open or inspect a document."),
                new("edit", $"Edit a {d.Title} document from natural language or command instructions."),
                new("run-command", $"Execute a {d.Title} command ID directly on its MCP server."),
                new("switch-mode", "Switch the studio view between mcp (native canvas) and wasm-ui (the studio's web page)."),
            ],
            toolbar: [new("open", Icon: "link", Label: "Connect studio"), new("run-command", Icon: d.Icon, Label: d.DefaultCommandTitle)]);
    }

    [On]
    public async Task Open(ArtCraftStudioAppOpen request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var (mode, doc, webUrl, mcpUri, status) = await ResolveOpenSessionCoreAsync(
            request.Document, request.Mode, State.ExecutionMode, State.ActiveDocument, State.WebUrl, State.McpEndpointUri);
        await Show(State with { AppId = Descriptor.Id, ExecutionMode = mode, ActiveDocument = doc, WebUrl = webUrl, McpEndpointUri = mcpUri, Status = status });
    }

    [On]
    public Task Edit(ArtCraftStudioAppEdit request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ApplyExecutionAsync(
            NormalizeTextOrCurrent(request.Prompt, Descriptor.DefaultCommandId), null,
            NormalizeTextOrCurrent(request.Document, State.ActiveDocument), NormalizeModeOrCurrent(request.Mode, State.ExecutionMode));
    }

    [On]
    public Task RunCommand(ArtCraftStudioAppRunCommand request)
    {
        ArgumentNullException.ThrowIfNull(request);
        return ApplyExecutionAsync(
            NormalizeTextOrCurrent(request.CommandId, Descriptor.DefaultCommandId), request.ParametersJson,
            NormalizeTextOrCurrent(request.Document, State.ActiveDocument), NormalizeModeOrCurrent(request.Mode, State.ExecutionMode));
    }

    [On]
    public Task SwitchMode(ArtCraftStudioAppSwitchMode request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var nextMode = ArtCraftEngineRunner.NormalizeMode(request.Mode);
        return Show(State with { ExecutionMode = nextMode, Status = $"Switched {Descriptor.Title} execution backend to {FormatModeLabel(nextMode)}" });
    }

    protected override Node Render(ArtCraftStudioAppState state) => RenderStudioShell(
        state.Status, state.ActiveDocument, state.OutputDocument, state.WebUrl, state.ExecutionMode,
        "Layers & Channels", state.LayersOrTracks ?? [],
        headerActions:
        [
            .. ModeButtons(state.ExecutionMode, static mode => new ArtCraftStudioAppSwitchMode(mode)),
            PrimaryButton(Descriptor.DefaultCommandTitle, Icons.Play).Key("run-default").Small().Sends(new ArtCraftStudioAppRunCommand(Descriptor.DefaultCommandId, Descriptor.DefaultParametersJson, state.ActiveDocument, state.ExecutionMode)),
        ],
        inspectorExtras: [Text(state.LastCommandTitle).Muted()],
        mcpUri: state.McpEndpointUri);

    protected async Task ApplyExecutionAsync(string instructionOrCommand, string? explicitParamsJson, string targetDoc, string mode) =>
        await Show(State.ApplyEngineOutcome(await ExecuteStudioCommandAsync(instructionOrCommand, explicitParamsJson, targetDoc, mode)));
}

[Neuron("app.artcraft")]
[Screen("app.artcraft", Title = "ArtCraft", Icon = "artcraft:artcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class ArtCraftApp : ArtCraftStudioAppBase
{
    public ArtCraftApp() : this(null) { }
    [ActivatorUtilitiesConstructor]
    public ArtCraftApp(ILogger<ArtCraftApp>? logger = null) : base("artcraft", logger) { }
    public static AppBundle Bundle => CreateBundle<ArtCraftApp>("artcraft");
}

[Neuron("app.vectorcraft")]
[Screen("app.vectorcraft", Title = "VectorCraft", Icon = "artcraft:vectorcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class VectorCraftApp : ArtCraftStudioAppBase
{
    public VectorCraftApp() : this(null) { }
    [ActivatorUtilitiesConstructor]
    public VectorCraftApp(ILogger<VectorCraftApp>? logger = null) : base("vectorcraft", logger) { }
    public static AppBundle Bundle => CreateBundle<VectorCraftApp>("vectorcraft");
}

[Neuron("app.lightcraft")]
[Screen("app.lightcraft", Title = "LightCraft", Icon = "artcraft:lightcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class LightCraftApp : ArtCraftStudioAppBase
{
    public LightCraftApp() : this(null) { }
    [ActivatorUtilitiesConstructor]
    public LightCraftApp(ILogger<LightCraftApp>? logger = null) : base("lightcraft", logger) { }
    public static AppBundle Bundle => CreateBundle<LightCraftApp>("lightcraft");
}

[Neuron("app.effectcraft")]
[Screen("app.effectcraft", Title = "EffectCraft", Icon = "artcraft:effectcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class EffectCraftApp : ArtCraftStudioAppBase
{
    public EffectCraftApp() : this(null) { }
    [ActivatorUtilitiesConstructor]
    public EffectCraftApp(ILogger<EffectCraftApp>? logger = null) : base("effectcraft", logger) { }
    public static AppBundle Bundle => CreateBundle<EffectCraftApp>("effectcraft");
}

[Neuron("app.designcraft")]
[Screen("app.designcraft", Title = "DesignCraft", Icon = "artcraft:designcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class DesignCraftApp : ArtCraftStudioAppBase
{
    public DesignCraftApp() : this(null) { }
    [ActivatorUtilitiesConstructor]
    public DesignCraftApp(ILogger<DesignCraftApp>? logger = null) : base("designcraft", logger) { }
    public static AppBundle Bundle => CreateBundle<DesignCraftApp>("designcraft");
}

[Neuron("app.pdfcraft")]
[Screen("app.pdfcraft", Title = "PdfCraft", Icon = "artcraft:pdfcraft", Category = "Workspace", Launch = AppLaunch.Maximized)]
public sealed class PdfCraftApp : ArtCraftStudioAppBase
{
    public PdfCraftApp() : this(null) { }
    [ActivatorUtilitiesConstructor]
    public PdfCraftApp(ILogger<PdfCraftApp>? logger = null) : base("pdfcraft", logger) { }
    public static AppBundle Bundle => CreateBundle<PdfCraftApp>("pdfcraft");
}

[Neuron("app.wordcraft")]
[Screen("app.wordcraft", Title = "WordCraft", Icon = "artcraft:wordcraft", Category = "Workspace", Launch = AppLaunch.Maximized)]
public sealed class WordCraftApp : ArtCraftStudioAppBase
{
    public WordCraftApp() : this(null) { }
    [ActivatorUtilitiesConstructor]
    public WordCraftApp(ILogger<WordCraftApp>? logger = null) : base("wordcraft", logger) { }
    public static AppBundle Bundle => CreateBundle<WordCraftApp>("wordcraft");
}

[Neuron("app.soundcraft")]
[Screen("app.soundcraft", Title = "SoundCraft", Icon = "artcraft:soundcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class SoundCraftApp : ArtCraftStudioAppBase
{
    public SoundCraftApp() : this(null) { }
    [ActivatorUtilitiesConstructor]
    public SoundCraftApp(ILogger<SoundCraftApp>? logger = null) : base("soundcraft", logger) { }
    public static AppBundle Bundle => CreateBundle<SoundCraftApp>("soundcraft");
}

[Neuron("app.deckcraft")]
[Screen("app.deckcraft", Title = "DeckCraft", Icon = "artcraft:deckcraft", Category = "Workspace", Launch = AppLaunch.Maximized)]
public sealed class DeckCraftApp : ArtCraftStudioAppBase
{
    public DeckCraftApp() : this(null) { }
    [ActivatorUtilitiesConstructor]
    public DeckCraftApp(ILogger<DeckCraftApp>? logger = null) : base("deckcraft", logger) { }
    public static AppBundle Bundle => CreateBundle<DeckCraftApp>("deckcraft");
}

[Neuron("app.cadcraft")]
[Screen("app.cadcraft", Title = "CADCraft", Icon = "artcraft:cadcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class CadCraftApp : ArtCraftStudioAppBase
{
    public CadCraftApp() : this(null) { }
    [ActivatorUtilitiesConstructor]
    public CadCraftApp(ILogger<CadCraftApp>? logger = null) : base("cadcraft", logger) { }
    public static AppBundle Bundle => CreateBundle<CadCraftApp>("cadcraft");
}

[Neuron("app.gridcraft")]
[Screen("app.gridcraft", Title = "GridCraft", Icon = "artcraft:gridcraft", Category = "Workspace", Dock = 3, Launch = AppLaunch.Maximized)]
public sealed class GridCraftApp : ArtCraftStudioAppBase
{
    public GridCraftApp() : this(null) { }
    [ActivatorUtilitiesConstructor]
    public GridCraftApp(ILogger<GridCraftApp>? logger = null) : base("gridcraft", logger) { }
    public static AppBundle Bundle => CreateBundle<GridCraftApp>("gridcraft");
}

[Neuron("app.figcraft")]
[Screen("app.figcraft", Title = "FigCraft", Icon = "artcraft:figcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class FigCraftApp : ArtCraftStudioAppBase
{
    public FigCraftApp() : this(null) { }
    [ActivatorUtilitiesConstructor]
    public FigCraftApp(ILogger<FigCraftApp>? logger = null) : base("figcraft", logger) { }
    public static AppBundle Bundle => CreateBundle<FigCraftApp>("figcraft");
}

[Neuron("app.texturecraft")]
[Screen("app.texturecraft", Title = "TextureCraft", Icon = "artcraft:texturecraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class TextureCraftApp : ArtCraftStudioAppBase
{
    public TextureCraftApp() : this(null) { }
    [ActivatorUtilitiesConstructor]
    public TextureCraftApp(ILogger<TextureCraftApp>? logger = null) : base("texturecraft", logger) { }
    public static AppBundle Bundle => CreateBundle<TextureCraftApp>("texturecraft");
}

[Neuron("app.materialcraft")]
[Screen("app.materialcraft", Title = "MaterialCraft", Icon = "artcraft:materialcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class MaterialCraftApp : ArtCraftStudioAppBase
{
    public MaterialCraftApp() : this(null) { }
    [ActivatorUtilitiesConstructor]
    public MaterialCraftApp(ILogger<MaterialCraftApp>? logger = null) : base("materialcraft", logger) { }
    public static AppBundle Bundle => CreateBundle<MaterialCraftApp>("materialcraft");
}

[Neuron("app.solidcraft")]
[Screen("app.solidcraft", Title = "SolidCraft", Icon = "artcraft:solidcraft", Category = "Studio", Launch = AppLaunch.Maximized)]
public sealed class SolidCraftApp : ArtCraftStudioAppBase
{
    public SolidCraftApp() : this(null) { }
    [ActivatorUtilitiesConstructor]
    public SolidCraftApp(ILogger<SolidCraftApp>? logger = null) : base("solidcraft", logger) { }
    public static AppBundle Bundle => CreateBundle<SolidCraftApp>("solidcraft");
}
