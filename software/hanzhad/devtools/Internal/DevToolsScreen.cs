using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Hanzhad.Software.DevTools.Contracts;
using IntoChat.Invocation;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Tools;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Telemetry;
using Microsoft.Extensions.Configuration;
using Orleans;
using Orleans.Runtime;

namespace Hanzhad.Software.DevTools.Internal;

[GenerateSerializer, Alias("devtools.screen-state")]
internal sealed record DevToolsScreenState(
    [property: Id(0)] string? InspectedServiceId = null,
    [property: Id(1)] int HealthCheckCount = 1,
    [property: Id(2)] string? StatusBanner = null,
    [property: Id(3)] string? ConsoleLogTail = null)
{
    public DevToolsScreenState() : this(null, 1, null, null) { }
}

[Signal("devtools.ui.open-ui")]
public sealed record DevToolsOpenServiceUi(string ServiceId) : Signal;

[Signal("devtools.ui.back-to-stack")]
public sealed record DevToolsBackToStack : Signal;

[Signal("devtools.ui.refresh")]
public sealed record DevToolsRefreshHealth : Signal;

[Signal("devtools.ui.execute-command")]
public sealed record DevToolsExecuteCommand(string ResourceId, string CommandName) : Signal;

[Signal("devtools.ui.load-logs")]
public sealed record DevToolsLoadLogs(string ResourceId) : Signal;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(DevToolsScreenState))]
internal sealed partial class DevToolsScreenJsonContext : JsonSerializerContext;

internal sealed record LiveDevServiceItem(
    string Id,
    string DisplayName,
    string BrandAsset,
    string StatusSummary,
    string EndpointUrl,
    string? EmbeddedUiUrl,
    bool AssistantAccessible);

[GrainType("app.devtools")]
[OwnerSurface]
[Screen("app.devtools", Title = "DevTools Stack", Icon = "code-xml", Category = "Developer", Dock = 14)]
internal sealed class DevToolsScreen(
    [PersistentState("devtools-screen-v5", "brain-state")] IPersistentState<DevToolsScreenState> state,
    IEnumerable<IDevStackServiceContributor>? contributors = null,
    ISoftwareMcpToolProvider? mcpTools = null,
    IConfiguration? configuration = null)
    : Screen<DevToolsScreenState>(state), IDevToolsScreen
{
    private static readonly SoftwareId AspireSoftwareId = new("microsoft", "aspire");
    private LiveDevServiceItem[] _services = [];
    private bool _aspireConnected;
    private string? _aspireDashboardUrl;

    static DevToolsScreen()
    {
        RuntimeProtocol.Register(DevToolsScreenJsonContext.Default);
    }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<DevToolsScreen>(
        "devtools",
        "1.6.0",
        description: "DevTools Stack Launchpad backed by official .NET Aspire MCP in dev mode and live local runtime endpoints in standalone mode.",
        operations:
        [
            new("open", "Open DevTools Stack Launchpad."),
        ]);

    public View Render() => Preview(State);

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        await RefreshServicesAsync(cancellationToken);
    }

    private bool IsAspireMcpActive()
        => mcpTools?.ListMcpSoftware().Any(static s => s.Id == AspireSoftwareId) == true;

    private string ResolveKernelBaseUrl()
    {
        var raw = configuration?["ASPNETCORE_URLS"];
        if (!string.IsNullOrWhiteSpace(raw))
        {
            var first = raw.Split(';', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)[0].TrimEnd('/');
            if (first.Length > 0)
            {
                return first;
            }
        }

        return "http://127.0.0.1:5310";
    }

    private async Task RefreshServicesAsync(CancellationToken ct = default)
    {
        _aspireDashboardUrl = configuration?["IntoChatOS:AspireDashboardUrl"]
            ?? configuration?["ASPIRE_DASHBOARD_URL"]
            ?? configuration?["DOTNET_DASHBOARD_URLS"];

        var items = new List<LiveDevServiceItem>();
        _aspireConnected = false;

        if (IsAspireMcpActive())
        {
            try
            {
                var res = await mcpTools!.InvokeToolAsync(AspireSoftwareId, "list_resources", "{}", ct: ct);
                if (res.Succeeded && !string.IsNullOrWhiteSpace(res.Content))
                {
                    _aspireConnected = true;
                    ParseAspireResources(res.Content, items);
                }
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _aspireConnected = false;
            }
        }

        if (!_aspireConnected || items.Count == 0)
        {
            var kernelBase = ResolveKernelBaseUrl();
            var byId = new Dictionary<string, LiveDevServiceItem>(StringComparer.OrdinalIgnoreCase);

            if (contributors is not null)
            {
                foreach (var contributor in contributors)
                {
                    var desc = await contributor.DescribeServiceAsync(ct);
                    var endpoint = ResolveRelativeUrl(kernelBase, desc.EndpointUrl);
                    var uiUrl = ResolveRelativeUrl(kernelBase, desc.EmbeddedUiUrl ?? desc.EndpointUrl);
                    byId[desc.Id] = new LiveDevServiceItem(
                        desc.Id,
                        desc.DisplayName,
                        desc.BrandAsset,
                        desc.StatusSummary,
                        endpoint,
                        uiUrl,
                        desc.AssistantAccessible);
                }
            }

            if (!byId.ContainsKey("orleans"))
            {
                byId["orleans"] = new LiveDevServiceItem(
                    "orleans",
                    "Microsoft Orleans",
                    "assets/icons/brands/orleans.png",
                    "Active · Local Silo",
                    $"{kernelBase}/orleans/",
                    $"{kernelBase}/orleans/",
                    true);
            }

            byId.TryAdd("devui", new LiveDevServiceItem(
                "devui",
                "Agent DevUI",
                "assets/icons/brands/devui.png",
                "Active · Microsoft Agent Framework DevUI",
                $"{kernelBase}/devui/",
                $"{kernelBase}/devui/",
                true));

            byId.TryAdd("relatedb", new LiveDevServiceItem(
                "relatedb",
                "RelateDB Studio",
                "assets/icons/brands/relatedb.png",
                "Active · Cypher 25 Property Graph",
                $"{kernelBase}/relate/",
                $"{kernelBase}/relate/",
                true));

            items.AddRange(byId.Values);
        }

        _services = [.. items];
    }

    private static void ParseAspireResources(string raw, List<LiveDevServiceItem> items)
    {
        var trimmed = raw.TrimStart();
        if (trimmed.Length == 0 || (trimmed[0] != '{' && trimmed[0] != '['))
        {
            return;
        }

        try
        {
            using var doc = JsonDocument.Parse(trimmed);
            var root = doc.RootElement;
            IEnumerable<JsonElement> array = root.ValueKind == JsonValueKind.Array
                ? root.EnumerateArray()
                : root.TryGetProperty("resources", out var r) && r.ValueKind == JsonValueKind.Array
                    ? r.EnumerateArray()
                    : [];

            foreach (var item in array)
            {
                if (item.ValueKind != JsonValueKind.Object) { continue; }
                var name = item.TryGetProperty("name", out var n) ? n.GetString() : null;
                if (string.IsNullOrWhiteSpace(name)) { continue; }
                var state = item.TryGetProperty("state", out var st) ? st.GetString() ?? "Running" : "Running";
                var url = string.Empty;
                if (item.TryGetProperty("urls", out var urls) && urls.ValueKind == JsonValueKind.Array)
                {
                    foreach (var u in urls.EnumerateArray())
                    {
                        var candidate = u.ValueKind == JsonValueKind.String
                            ? u.GetString()
                            : u.TryGetProperty("url", out var up) ? up.GetString() : null;
                        if (!string.IsNullOrWhiteSpace(candidate)) { url = candidate; break; }
                    }
                }

                items.Add(new LiveDevServiceItem(
                    name,
                    name,
                    BrandAssetFor(name),
                    state,
                    url,
                    url.Length > 0 ? url : null,
                    true));
            }
        }
        catch (JsonException)
        {
        }
    }

    private static string ResolveRelativeUrl(string kernelBase, string url)
        => url.StartsWith('/') ? kernelBase + url : url;

    private static string BrandAssetFor(string resourceName)
    {
        var lower = resourceName.ToLowerInvariant();
        if (lower.Contains("postgres")) { return "assets/icons/brands/postgresql.png"; }
        if (lower.Contains("qdrant")) { return "assets/icons/brands/qdrant.png"; }
        if (lower.Contains("orleans")) { return "assets/icons/brands/orleans.png"; }
        if (lower.Contains("relate")) { return "assets/icons/brands/relatedb.png"; }
        if (lower.Contains("clickhouse")) { return "assets/icons/brands/clickhouse.png"; }
        if (lower.Contains("docker")) { return "assets/icons/brands/docker.png"; }
        return "assets/icons/brands/aspire.png";
    }

    protected override View Render(DevToolsScreenState s)
    {
        if (!string.IsNullOrWhiteSpace(s.InspectedServiceId)
            && _services.FirstOrDefault(svc => string.Equals(svc.Id, s.InspectedServiceId, StringComparison.OrdinalIgnoreCase)) is { } selected)
        {
            var inspectorChildren = new List<Node>
            {
                Layout.HStack(
                    Space.Sm,
                    new Button("btn:back-to-stack", "Back to Stack", Command: Sends(new DevToolsBackToStack()), Icon: "chevron-left", Variant: ButtonVariant.Secondary),
                    new BrandIcon($"brand:inspect:{selected.Id}", selected.BrandAsset, Size: 24),
                    new Heading(selected.DisplayName, Level: 2, Subtitle: selected.StatusSummary),
                    new Badge(selected.AssistantAccessible ? "Assistant Ready" : "Owner Only", "success")),
                new PropertyGrid(
                    "grid:devtools-diagnostics",
                    [
                        new PropertyGridRow("Resource ID", selected.Id, Copyable: true),
                        new PropertyGridRow("Endpoint", string.IsNullOrWhiteSpace(selected.EndpointUrl) ? "(none)" : selected.EndpointUrl, Copyable: true),
                        new PropertyGridRow("Embedded UI", selected.EmbeddedUiUrl ?? selected.EndpointUrl, Copyable: true),
                        new PropertyGridRow("Runtime", _aspireConnected ? ".NET Aspire MCP Connected" : "Standalone Kernel"),
                    ],
                    Title: "Runtime Diagnostics"),
            };

            if (_aspireConnected)
            {
                inspectorChildren.Add(Layout.HStack(
                    Space.Xs,
                    new Button($"btn:logs:{selected.Id}", "Load Console Logs", Command: Sends(new DevToolsLoadLogs(selected.Id)), Icon: "terminal", Variant: ButtonVariant.Secondary),
                    new Button($"btn:restart:{selected.Id}", "Restart Resource", Command: Sends(new DevToolsExecuteCommand(selected.Id, "resource-restart")), Icon: "refresh-cw", Variant: ButtonVariant.Primary)));
            }

            if (!string.IsNullOrWhiteSpace(s.StatusBanner))
            {
                inspectorChildren.Add(new StatusPill(StatusKind.Done, s.StatusBanner));
            }

            if (!string.IsNullOrWhiteSpace(s.ConsoleLogTail))
            {
                inspectorChildren.Add(new CodeBlock(s.ConsoleLogTail, "log", $"{selected.Id}.log"));
            }

            if (!string.IsNullOrWhiteSpace(selected.EmbeddedUiUrl ?? selected.EndpointUrl))
            {
                inspectorChildren.Add(new Viewport("viewport:devtools-inspector", selected.DisplayName, selected.EmbeddedUiUrl ?? selected.EndpointUrl, AllowPopOut: true));
            }

            return new View($"DevTools · {selected.DisplayName}", Layout.VStack(Space.Md, [.. inspectorChildren]));
        }

        var cards = new List<Node>();
        foreach (var svc in _services)
        {
            cards.Add(new Panel(
                $"svc-card:{svc.Id}",
                [
                    Layout.VStack(
                        Space.Sm,
                        Layout.HStack(
                            Space.Xs,
                            new BrandIcon($"brand:{svc.Id}", svc.BrandAsset, Size: 24),
                            new Heading(svc.DisplayName, Level: 3)),
                        new StatusPill(_aspireConnected ? StatusKind.Done : StatusKind.Idle, svc.StatusSummary),
                        Layout.HStack(
                            Space.Xs,
                            new Badge(svc.AssistantAccessible ? "Assistant Ready" : "Restricted", "info"),
                            new Button($"btn:open-ui:{svc.Id}", "Open UI", Command: Sends(new DevToolsOpenServiceUi(svc.Id)), Icon: "external-link", Variant: ButtonVariant.Primary))),
                ]));
        }

        var rootNodes = new List<Node>
        {
            Layout.HStack(
                Space.Sm,
                new Heading("DevTools Stack Launchpad", Level: 2, Subtitle: _aspireConnected
                    ? "Live .NET Aspire MCP resources, console logs, and resource commands."
                    : "Local runtime endpoints. Start with 'dotnet intochat.cs -d' for .NET Aspire Dashboard & Aspire MCP."),
                new Button("btn:devtools-refresh", "Refresh Health", Command: Sends(new DevToolsRefreshHealth()), Icon: "refresh-cw", Variant: ButtonVariant.Secondary),
                new Badge($"Checks: {s.HealthCheckCount.ToString(CultureInfo.InvariantCulture)}", "info")),
        };

        if (!string.IsNullOrWhiteSpace(_aspireDashboardUrl))
        {
            rootNodes.Add(new StatusPill(StatusKind.Done, $"Aspire Dashboard: {_aspireDashboardUrl}"));
        }
        else if (!_aspireConnected)
        {
            rootNodes.Add(new StatusPill(StatusKind.Idle, "Standalone mode · Run 'dotnet intochat.cs -d' for .NET Aspire Dashboard, OTLP & Aspire MCP."));
        }

        if (!string.IsNullOrWhiteSpace(s.StatusBanner))
        {
            rootNodes.Add(new StatusPill(StatusKind.Done, s.StatusBanner));
        }

        rootNodes.Add(new Grid(3, [.. cards], Gap: 12));

        return new View("DevTools Stack", Layout.VStack(Space.Md, [.. rootNodes]));
    }

    [On]
    public async Task On(DevToolsOpenServiceUi msg)
    {
        await RefreshServicesAsync();
        await Show(State with { InspectedServiceId = msg.ServiceId.Trim(), ConsoleLogTail = null, StatusBanner = null });
    }

    [On]
    public Task On(DevToolsBackToStack _)
        => Show(State with { InspectedServiceId = null, ConsoleLogTail = null, StatusBanner = null });

    [On]
    public async Task On(DevToolsRefreshHealth _)
    {
        await RefreshServicesAsync();
        IntoChatTelemetry.DevToolsHealthChecks.Add(1, new KeyValuePair<string, object?>("services", _services.Length));
        await Show(State with
        {
            HealthCheckCount = State.HealthCheckCount + 1,
            StatusBanner = _aspireConnected
                ? $"Connected to .NET Aspire MCP ({_services.Length} live resources)."
                : $"Standalone kernel active ({_services.Length} local endpoints).",
        });
    }

    [On]
    public async Task On(DevToolsExecuteCommand msg)
    {
        if (!IsAspireMcpActive())
        {
            await Show(State with { StatusBanner = "Aspire MCP unavailable in standalone mode." });
            return;
        }

        var args = $"{{\"resourceName\":\"{msg.ResourceId}\",\"commandName\":\"{msg.CommandName}\"}}";
        var res = await mcpTools!.InvokeToolAsync(AspireSoftwareId, "execute_resource_command", args);
        await RefreshServicesAsync();
        await Show(State with { StatusBanner = res.Succeeded ? $"Executed '{msg.CommandName}' on '{msg.ResourceId}'." : (res.Error ?? res.Content) });
    }

    [On]
    public async Task On(DevToolsLoadLogs msg)
    {
        if (!IsAspireMcpActive())
        {
            await Show(State with { StatusBanner = "Aspire MCP unavailable in standalone mode." });
            return;
        }

        var args = $"{{\"resourceName\":\"{msg.ResourceId}\"}}";
        var res = await mcpTools!.InvokeToolAsync(AspireSoftwareId, "list_console_logs", args);
        await Show(State with
        {
            ConsoleLogTail = res.Succeeded && !string.IsNullOrWhiteSpace(res.Content) ? res.Content : "(no console log lines yet)",
        });
    }
}

internal sealed class DevToolsSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: DevToolsSoftware.PackageId,
        SectionTitle: "DevTools & DevContainers",
        Icon: "code-xml",
        Fields:
        [
            new SettingField("devtools.ci_runners.api_key", "CI Runners API Key", "string", "Stored in Ring-0 PIN-Vault.", Secret: true),
        ],
        Section: SettingsSectionId.Apps);
}
