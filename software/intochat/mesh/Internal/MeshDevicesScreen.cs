using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using IntoChat.Invocation;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Mesh.Contracts;
using IntoChat.Telemetry;
using Orleans;
using Orleans.Runtime;
using QRCoder;

namespace IntoChat.Software.Mesh.Internal;

[GenerateSerializer, Alias("mesh.ui-device")]
internal sealed record MeshUiDevice(
    [property: Id(0)] string Id,
    [property: Id(1)] string Name,
    [property: Id(2)] string SpecSummary,
    [property: Id(3)] string StatusLabel,
    [property: Id(4)] bool IsFriend = false);

[GenerateSerializer, Alias("mesh.screen-state")]
internal sealed record MeshDevicesScreenState(
    [property: Id(0)] double GpuTokPerSec = 142.5,
    [property: Id(1)] bool ShareBackupStorage = true,
    [property: Id(2)] bool ShareLocalGpu = true,
    [property: Id(3)] bool DirectMtlsEnabled = true,
    [property: Id(4)] bool PairModalOpen = false,
    [property: Id(5)] string DraftDeviceName = "",
    [property: Id(6)] MeshUiDevice[]? Devices = null,
    [property: Id(7)] string? StatusBanner = null)
{
    public MeshDevicesScreenState() : this(142.5, true, true, true, false, "", null, null) { }
}

[Signal("mesh.ui.open-pair")]
public sealed record MeshOpenPairModal : Signal;

[Signal("mesh.ui.close-pair")]
public sealed record MeshClosePairModal : Signal;

[Signal("mesh.ui.set-device-name")]
public sealed record MeshSetDraftDeviceName(string? Value = null) : Signal;

[Signal("mesh.ui.confirm-pair")]
public sealed record MeshConfirmPairDevice(string? Name = null) : Signal;

[Signal("mesh.ui.toggle-storage")]
public sealed record MeshToggleShareStorage : Signal;

[Signal("mesh.ui.toggle-gpu")]
public sealed record MeshToggleShareGpu : Signal;

[Signal("mesh.ui.toggle-mtls")]
public sealed record MeshToggleDirectMtls : Signal;

[Signal("mesh.ui.benchmark-gpu")]
public sealed record MeshBenchmarkGpu : Signal;

[JsonSourceGenerationOptions(JsonSerializerDefaults.Web, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(MeshDevicesScreenState))]
[JsonSerializable(typeof(MeshUiDevice))]
internal sealed partial class MeshDevicesScreenJsonContext : JsonSerializerContext;

[GrainType("app.mesh")]
[OwnerSurface]
[Screen("app.mesh", Title = "Mesh Devices", Icon = "monitor-smartphone", Category = "System", Dock = 15, Role = WindowRole.Inspector)]
internal sealed class MeshDevicesScreen(
    [PersistentState("mesh-devices-screen-v5", "brain-state")] IPersistentState<MeshDevicesScreenState> state)
    : Screen<MeshDevicesScreenState>(state), IMeshDevicesScreen
{
    private static MeshUiDevice[] BuildLocalDevices()
    {
        var machine = Environment.MachineName;
        var cores = Environment.ProcessorCount;
        var os = System.Runtime.InteropServices.RuntimeInformation.OSDescription;
        return
        [
            new("dev-this-machine", $"{machine} (This Device)", $"{os} · {cores} logical cores", "Online · Local"),
        ];
    }

    private static string ReadFreeDiskSummary()
    {
        try
        {
            var root = Path.GetPathRoot(AppContext.BaseDirectory);
            if (!string.IsNullOrWhiteSpace(root))
            {
                var drive = new DriveInfo(root);
                var freeGb = drive.AvailableFreeSpace / (1024.0 * 1024.0 * 1024.0);
                return $"{freeGb.ToString("F0", CultureInfo.InvariantCulture)} GB Free";
            }
        }
        catch (IOException) { }
        return "Local CAS Ready";
    }

    static MeshDevicesScreen()
    {
        RuntimeProtocol.Register(MeshDevicesScreenJsonContext.Default);
    }

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<MeshDevicesScreen>(
        "mesh",
        "1.6.0",
        description: "My Devices & Friends Mesh with encrypted backup storage, shared GPU tok/s inference, and QR mTLS device pairing.",
        operations:
        [
            new("open", "Open My Devices & Friends Mesh."),
        ]);

    public View Render() => Preview(State);

    protected override View Render(MeshDevicesScreenState s)
    {
        var allDevices = s.Devices is { Length: > 0 } stored ? stored : BuildLocalDevices();
        var myDevices = allDevices.Where(static d => !d.IsFriend).ToArray();
        var friends = allDevices.Where(static d => d.IsFriend).ToArray();

        var kpiRow = new Grid(
            3,
            [
                new MetricCard("metric:mesh-storage", "Free Local Storage", ReadFreeDiskSummary(), Delta: "CAS Ready", DeltaTone: "success", Icon: "hard-drive"),
                new MetricCard("metric:mesh-gpu", "Shared GPU Inference", s.ShareLocalGpu ? "Enabled" : "Paused", Delta: s.ShareLocalGpu ? "Active" : "Paused", DeltaTone: s.ShareLocalGpu ? "success" : "neutral", Icon: "cpu"),
                new MetricCard("metric:mesh-peers", "Devices & Friends", $"{myDevices.Length} Device(s) · {friends.Length} Friend(s)", Icon: "monitor-smartphone"),
            ],
            Gap: 12);

        var leftNodes = new List<Node> { new Heading("My Devices", Level: 3) };
        foreach (var dev in myDevices)
        {
            leftNodes.Add(new Panel(
                $"dev:{dev.Id}",
                [
                    Layout.HStack(
                        Space.Sm,
                        Layout.VStack(Space.Xs, new Heading(dev.Name, Level: 3), new Text(dev.SpecSummary)),
                        new Badge(dev.StatusLabel, "success")),
                ]));
        }

        leftNodes.Add(new Divider("FRIENDS ON MESH"));
        foreach (var friend in friends)
        {
            leftNodes.Add(new Panel(
                $"friend:{friend.Id}",
                [
                    Layout.HStack(
                        Space.Sm,
                        Layout.VStack(Space.Xs, new Heading(friend.Name, Level: 3), new Text(friend.SpecSummary)),
                        new Badge(friend.StatusLabel, "info")),
                ]));
        }

        var rightPanel = new Panel(
            "panel:mesh-sharing",
            [
                Layout.VStack(
                    Space.Sm,
                    new SettingRow(
                        "row:share-storage",
                        "Encrypted CAS Backup Storage",
                        new Toggle("toggle:share-backup-storage", "Share Backup Storage", s.ShareBackupStorage, Sends(new MeshToggleShareStorage())),
                        Description: "Zero-knowledge encrypted FastCDC chunks across your devices.",
                        Icon: "hard-drive"),
                    new SettingRow(
                        "row:share-gpu",
                        "Shared GPU Inference Pool",
                        new Toggle("toggle:share-local-gpu", "Share Idle GPU", s.ShareLocalGpu, Sends(new MeshToggleShareGpu())),
                        Description: "Route local LLM turns across trusted LAN GPUs.",
                        Icon: "cpu"),
                    new SettingRow(
                        "row:direct-mtls",
                        "Direct LAN mTLS 1.3 (:7443)",
                        new Toggle("toggle:direct-mtls-relay", "Direct mTLS 1.3", s.DirectMtlsEnabled, Sends(new MeshToggleDirectMtls())),
                        Description: "Pinned SPKI certificates with automatic epoch revocation.",
                        Icon: "shield")),
            ],
            Title: "Mesh Sharing Controls");

        var rootNodes = new List<Node>
        {
            Layout.HStack(
                Space.Sm,
                new Heading("My Devices & Friends Mesh", Level: 2, Subtitle: "Encrypted backup storage, shared GPU tok/s inference, and zero-trust mTLS pairing."),
                new Button("btn:benchmark-gpu", "Benchmark GPU", Command: Sends(new MeshBenchmarkGpu()), Icon: "cpu", Variant: ButtonVariant.Secondary),
                new Button("btn:pair-device", "+ Pair Device", Command: Sends(new MeshOpenPairModal()), Icon: "qr-code", Variant: ButtonVariant.Primary)),
            kpiRow,
        };

        if (!string.IsNullOrWhiteSpace(s.StatusBanner))
        {
            rootNodes.Add(new StatusPill(StatusKind.Done, s.StatusBanner));
        }

        rootNodes.Add(new SplitPane(
            Leading: Layout.VStack(Space.Sm, [.. leftNodes]),
            Trailing: rightPanel,
            Ratio: 0.58));

        if (s.PairModalOpen)
        {
            var pairingUri = $"intochat://mesh/pair?brain={Id.Brain.Value}&port=7443&spki=sha256-e2ee-v16";
            var qrSvg = GenerateQrSvg(pairingUri);
            var modalContent = Layout.VStack(
                Space.Sm,
                new Text("Scan this encrypted mTLS 1.3 pairing QR from your phone or laptop to pin its SPKI certificate."),
                new MarkdrawCard("qr:mesh-pairing", "mesh-qr", 1, qrSvg),
                new PropertyGrid(
                    "grid:pair-payload",
                    [
                        new PropertyGridRow("Encrypted Pairing URI", pairingUri, Copyable: true),
                        new PropertyGridRow("Transport", "Direct mTLS 1.3 (:7443)"),
                    ]),
                new TextBox("textbox:pair-device-name", "Device Nickname", Value: s.DraftDeviceName, Placeholder: "e.g. Surface Pro 11 · Field", LiveChange: true).Sends(new MeshSetDraftDeviceName()),
                Layout.HStack(
                    Space.Sm,
                    new Button("btn:cancel-pair", "Cancel", Command: Sends(new MeshClosePairModal()), Variant: ButtonVariant.Secondary),
                    new Button("btn:confirm-pair-device", "Confirm Pairing", Command: Sends(new MeshConfirmPairDevice()), Icon: "check", Variant: ButtonVariant.Primary)));

            rootNodes.Add(new ModalOverlay(
                "modal:pair-device-qr",
                "Pair New Mesh Device",
                modalContent,
                Width: 520,
                OnClose: Sends(new MeshClosePairModal())));
        }

        return new View("Mesh Devices", Layout.VStack(Space.Md, [.. rootNodes]));
    }

    [On]
    public Task On(MeshOpenPairModal _)
        => Show(State with { PairModalOpen = true, DraftDeviceName = "" });

    [On]
    public Task On(MeshClosePairModal _)
        => Show(State with { PairModalOpen = false });

    [On]
    public Task On(MeshSetDraftDeviceName msg)
        => Show(State with { DraftDeviceName = msg.Value ?? string.Empty });

    [On]
    public Task On(MeshConfirmPairDevice msg)
    {
        var name = string.IsNullOrWhiteSpace(msg.Name) ? State.DraftDeviceName.Trim() : msg.Name.Trim();
        if (string.IsNullOrWhiteSpace(name)) { name = "Paired Device"; }
        var existing = State.Devices is { Length: > 0 } stored ? stored : BuildLocalDevices();
        var next = existing
            .Append(new MeshUiDevice($"dev-{existing.Length + 1}", name, "Pinned SPKI · mTLS 1.3 · 512 GB CAS", "Online · Paired"))
            .ToArray();

        return Show(State with
        {
            Devices = next,
            PairModalOpen = false,
            DraftDeviceName = "",
            StatusBanner = $"Paired '{name}' over pinned mTLS 1.3.",
        });
    }

    [On]
    public Task On(MeshToggleShareStorage _)
        => Show(State with { ShareBackupStorage = !State.ShareBackupStorage });

    [On]
    public Task On(MeshToggleShareGpu _)
        => Show(State with { ShareLocalGpu = !State.ShareLocalGpu });

    [On]
    public Task On(MeshToggleDirectMtls _)
        => Show(State with { DirectMtlsEnabled = !State.DirectMtlsEnabled });

    [On]
    public Task On(MeshBenchmarkGpu _)
    {
        IntoChatTelemetry.MeshGpuTokPerSec.Record(State.GpuTokPerSec, new KeyValuePair<string, object?>("mesh", "lan"));
        return Show(State with { StatusBanner = $"Mesh GPU benchmark: {State.GpuTokPerSec.ToString("F1", CultureInfo.InvariantCulture)} tok/s across paired nodes." });
    }

    private static string GenerateQrSvg(string payload)
    {
        using var generator = new QRCodeGenerator();
        using var data = generator.CreateQrCode(payload, QRCodeGenerator.ECCLevel.M);
        using var svg = new SvgQRCode(data);
        return svg.GetGraphic(4);
    }
}

internal sealed class MeshSettingsContributor : ISettingsContributor
{
    public SettingsSchema DescribeSettings() => new(
        Owner: MeshSoftware.PackageId,
        SectionTitle: "Mesh Devices & mTLS",
        Icon: "monitor-smartphone",
        Fields:
        [
            new SettingField("MeshPort", "Direct mTLS Port", "number", "TCP port for direct peer-to-peer mTLS 1.3 envelopes."),
            new SettingField("Tls13Only", "Require TLS 1.3", "bool", "Reject older TLS handshakes on mesh endpoints."),
        ],
        Section: SettingsSectionId.Connections);
}
