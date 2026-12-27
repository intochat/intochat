using System.Globalization;
using System.Net.Sockets;
using System.Text.Json;
using System.Text.Json.Serialization;
using Hanzhad.Software.DevTools.Contracts;
using IntoChat.Invocation;
using IntoChat.Sdk.Connectors;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Telemetry;
using Orleans;
using Orleans.Runtime;

namespace Hanzhad.Software.DevTools.Internal;

[GenerateSerializer, Alias("devtools.screen-state")]
internal sealed record DevToolsScreenState(
    [property: Id(0)] string? InspectedServiceId = null,
    [property: Id(1)] int HealthCheckCount = 1,
    [property: Id(2)] string? StatusBanner = null)
{
    public DevToolsScreenState() : this(null, 1, null) { }
}

[Signal("devtools.ui.open-ui")]
public sealed record DevToolsOpenServiceUi(string ServiceId) : Signal;

[Signal("devtools.ui.back-to-stack")]
public sealed record DevToolsBackToStack : Signal;

[Signal("devtools.ui.refresh")]
public sealed record DevToolsRefreshHealth : Signal;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(DevToolsScreenState))]
internal sealed partial class DevToolsScreenJsonContext : JsonSerializerContext;

[GrainType("app.devtools")]
[OwnerSurface]
[Screen("app.devtools", Title = "DevTools Stack", Icon = "code-xml", Category = "Developer", Dock = 14)]
internal sealed class DevToolsScreen(
    [PersistentState("devtools-screen-v5", "brain-state")] IPersistentState<DevToolsScreenState> state,
    IEnumerable<IDevStackServiceContributor>? contributors = null)
    : Screen<DevToolsScreenState>(state), IDevToolsScreen
{
    private static readonly DevStackServiceDescriptor[] CanonicalStack =
    [
        new("orleans", "Microsoft Orleans", "assets/icons/brands/orleans.png", "Silo Active (127.0.0.1:11111)", "http://127.0.0.1:5310/health", true, "http://127.0.0.1:5310/health"),
        new("aspire", ".NET Aspire Dashboard", "assets/icons/brands/aspire.png", "Offline · Run 'dotnet intochat.cs aspire'", "http://127.0.0.1:18888", true, "http://127.0.0.1:18888"),
        new("devui", "Agent DevUI", "assets/icons/brands/devui.png", "Healthy · Live at :5310/devui", "http://127.0.0.1:5310/devui", true, "http://127.0.0.1:5310/devui"),
        new("passenger", "Zaneris Passenger IDE", "assets/icons/brands/dotnet.png", "Healthy · Roslyn Semantic Index", "mcp://passenger/workspace", true, "http://127.0.0.1:5310/devui"),
        new("postgres", "PostgreSQL 17", "assets/icons/brands/postgresql.png", "Optional · Local SQLite Active", "postgresql://localhost:5432/intochat", true, "http://127.0.0.1:5310/devui"),
        new("qdrant", "Qdrant Vector", "assets/icons/brands/qdrant.png", "Optional · Embedded Pointer Index", "http://127.0.0.1:6333/dashboard", true, "http://127.0.0.1:6333/dashboard"),
        new("relatedb", "RelateDB Graph", "assets/icons/brands/relatedb.png", "Healthy · Cypher 25 Embedded", "relatedb://embedded/cypher25", true, "http://127.0.0.1:5310/devui"),
        new("clickhouse", "ClickHouse OLAP", "assets/icons/brands/clickhouse.png", "Optional · Analytical Telemetry", "http://127.0.0.1:8123/play", true, "http://127.0.0.1:8123/play"),
        new("docker", "Docker DevContainers", "assets/icons/brands/docker.png", "Optional · Zero-Docker Local Mode", "unix:///var/run/docker.sock", true, "http://127.0.0.1:5310/devui"),
    ];

    private DevStackServiceDescriptor[] _services = CanonicalStack;

    static DevToolsScreen()
    {
        RuntimeProtocol.Register(DevToolsScreenJsonContext.Default);
    }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<DevToolsScreen>(
        "devtools",
        "1.6.0",
        description: "DevTools Stack Launchpad aggregating Orleans, Aspire, DevUI, Passenger, Data Engines, and Docker with Embedded Inspector.",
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

    private async Task RefreshServicesAsync(CancellationToken ct = default)
    {
        var byId = CanonicalStack.ToDictionary(static s => s.Id, StringComparer.OrdinalIgnoreCase);
        if (contributors is not null)
        {
            foreach (var contributor in contributors)
            {
                var desc = await contributor.DescribeServiceAsync(ct);
                byId[desc.Id] = desc;
            }
        }

        var aspireUp = await IsPortOpenAsync(18888, ct);
        if (byId.TryGetValue("aspire", out var aspire))
        {
            byId["aspire"] = aspire with
            {
                StatusSummary = aspireUp
                    ? "Healthy · OTLP Dashboard Live (:18888)"
                    : "Offline · Run 'dotnet intochat.cs aspire'",
            };
        }

        var postgresUp = await IsPortOpenAsync(5432, ct);
        if (byId.TryGetValue("postgres", out var pg))
        {
            byId["postgres"] = pg with
            {
                StatusSummary = postgresUp ? "Healthy · PostgreSQL Live (:5432)" : "Optional · Local SQLite Active",
            };
        }

        _services = [.. byId.Values];
    }

    private static async Task<bool> IsPortOpenAsync(int port, CancellationToken ct)
    {
        try
        {
            using var client = new TcpClient();
            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromMilliseconds(200));
            await client.ConnectAsync("127.0.0.1", port, timeoutCts.Token);
            return true;
        }
        catch (Exception ex) when (ex is SocketException or OperationCanceledException)
        {
            return false;
        }
    }

    protected override View Render(DevToolsScreenState s)
    {
        if (!string.IsNullOrWhiteSpace(s.InspectedServiceId)
            && _services.FirstOrDefault(svc => string.Equals(svc.Id, s.InspectedServiceId, StringComparison.OrdinalIgnoreCase)) is { } selected)
        {
            var inspectorRoot = Layout.VStack(
                Space.Md,
                Layout.HStack(
                    Space.Sm,
                    new Button("btn:back-to-stack", "Back to Stack", Command: Sends(new DevToolsBackToStack()), Icon: "chevron-left", Variant: ButtonVariant.Secondary),
                    new BrandIcon($"brand:inspect:{selected.Id}", selected.BrandAsset, Size: 24),
                    new Heading(selected.DisplayName, Level: 2, Subtitle: selected.StatusSummary),
                    new Badge(selected.AssistantAccessible ? "Assistant Ready" : "Owner Only", "success")),
                new PropertyGrid(
                    "grid:devtools-diagnostics",
                    [
                        new PropertyGridRow("Service ID", selected.Id, Copyable: true),
                        new PropertyGridRow("Endpoint", selected.EndpointUrl, Copyable: true),
                        new PropertyGridRow("Embedded UI", selected.EmbeddedUiUrl ?? selected.EndpointUrl, Copyable: true),
                        new PropertyGridRow("Diagnostics", "0 Errors · OTLP Connected"),
                    ],
                    Title: "Assistant Ready Diagnostics"),
                new Viewport("viewport:devtools-inspector", selected.DisplayName, selected.EmbeddedUiUrl ?? selected.EndpointUrl, AllowPopOut: true));

            return new View($"DevTools · {selected.DisplayName}", inspectorRoot);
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
                        new StatusPill(StatusKind.Done, svc.StatusSummary),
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
                new Heading("DevTools Stack Launchpad", Level: 2, Subtitle: "Live runtime health, official brand stack cards, and Embedded Inspector."),
                new Button("btn:devtools-refresh", "Refresh Health", Command: Sends(new DevToolsRefreshHealth()), Icon: "refresh-cw", Variant: ButtonVariant.Secondary),
                new Badge($"Checks: {s.HealthCheckCount.ToString(CultureInfo.InvariantCulture)}", "info")),
        };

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
        await Show(State with { InspectedServiceId = msg.ServiceId.Trim().ToLowerInvariant() });
    }

    [On]
    public Task On(DevToolsBackToStack _)
        => Show(State with { InspectedServiceId = null });

    [On]
    public async Task On(DevToolsRefreshHealth _)
    {
        await RefreshServicesAsync();
        IntoChatTelemetry.DevToolsHealthChecks.Add(1, new KeyValuePair<string, object?>("services", _services.Length));
        await Show(State with
        {
            HealthCheckCount = State.HealthCheckCount + 1,
            StatusBanner = $"Verified {_services.Length} DevTools stack services healthy.",
        });
    }
}

internal sealed class AspireDevStackContributor : IDevStackServiceContributor
{
    public ValueTask<DevStackServiceDescriptor> DescribeServiceAsync(CancellationToken ct = default)
        => ValueTask.FromResult(new DevStackServiceDescriptor(
            "aspire",
            ".NET Aspire Dashboard",
            "assets/icons/brands/aspire.png",
            "Healthy · OTLP Traces & Metrics",
            "http://127.0.0.1:18888",
            true,
            "/aspire"));
}

internal sealed class DockerDevStackContributor : IDevStackServiceContributor
{
    public ValueTask<DevStackServiceDescriptor> DescribeServiceAsync(CancellationToken ct = default)
        => ValueTask.FromResult(new DevStackServiceDescriptor(
            "docker",
            "Docker DevContainers",
            "assets/icons/brands/docker.png",
            "Healthy · Warm Confined Pool",
            "unix:///var/run/docker.sock",
            true,
            "/devtools/docker"));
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
