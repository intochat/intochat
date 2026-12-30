using IntoChat.Invocation;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Manifests;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Storage.Confinement;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Software.Settings.Contracts;
using IntoChat.Telemetry;
using Microsoft.Extensions.DependencyInjection;
using Orleans;
using Orleans.Runtime;

namespace IntoChat.Software.Settings.Internal.Panes;

[GenerateSerializer, Alias("settings.onboarding-state")]
internal sealed record OnboardingState(
    [property: Id(0)] bool Completed = false,
    [property: Id(1)] string HardwareSummary = "Probing hardware…",
    [property: Id(2)] string RecommendedModelId = "",
    [property: Id(3)] string SelectedModelId = "",
    [property: Id(4)] string[]? DetectedExternalModels = null,
    [property: Id(5)] bool IsStarting = false,
    [property: Id(6)] string? StatusMessage = null,
    [property: Id(7)] int CurrentStep = 1,
    [property: Id(8)] string MascotId = "ino",
    [property: Id(9)] string CompanionName = "Ino",
    [property: Id(10)] string OwnerName = "Owner",
    [property: Id(11)] string IntelligenceMode = "local",
    [property: Id(12)] bool CustomizeModelsExpanded = false,
    [property: Id(13)] bool ShowFloatingCompanion = true,
    [property: Id(14)] bool AgreementsRejected = false,
    [property: Id(15)] string FileAccessScope = "full-local",
    [property: Id(16)] string[]? SelectedFolders = null)
{
    public OnboardingState()
        : this(false, "Probing hardware…", "", "", null, false, null, 1, "ino", "Ino", "Owner", "local", false, true, false, "full-local", null) { }
}

[Signal("onboarding.select-model")]
public sealed record SelectOnboardingModel(string Value = "") : Signal;

[Signal("onboarding.start-local")]
public sealed record StartLocalOnboarding(string? ModelId = null) : Signal;

[Signal("onboarding.use-detected")]
public sealed record UseDetectedLocalModel(string? ModelId = null) : Signal;

[Signal("onboarding.open-cloud")]
public sealed record OpenCloudOnboarding() : Signal;

[Signal("onboarding.go-step")]
public sealed record OnboardingGoStep(int Step = 1) : Signal;

[Signal("onboarding.step-mascot")]
public sealed record OnboardingStepMascot(int Delta = 1) : Signal;

[Signal("onboarding.select-mascot")]
public sealed record OnboardingSelectMascot(string MascotId = "ino") : Signal;

[Signal("onboarding.set-companion-name")]
public sealed record OnboardingSetCompanionName(string? Value = null) : Signal;

[Signal("onboarding.set-owner-name")]
public sealed record OnboardingSetOwnerName(string? Value = null) : Signal;

[Signal("onboarding.select-mode")]
public sealed record OnboardingSelectMode(string Value = "local") : Signal;

[Signal("onboarding.toggle-customize-models")]
public sealed record OnboardingToggleCustomizeModels() : Signal;

[Signal("onboarding.toggle-floating-companion")]
public sealed record OnboardingToggleFloatingCompanion() : Signal;

[Signal("onboarding.reject-agreements")]
public sealed record OnboardingRejectAgreements() : Signal;

[Signal("onboarding.set-file-access")]
public sealed record OnboardingSetFileAccessScope(string Value = "full-local") : Signal;

[Signal("onboarding.finish")]
public sealed record OnboardingFinish() : Signal;

[Signal("onboarding.skip")]
public sealed record OnboardingSkip() : Signal;

[GrainType("app.onboarding")]
[Screen("app.onboarding", Title = "Welcome to IntoChat", Icon = "sparkles", Category = "System", Role = WindowRole.Workspace, Width = 1040, Height = 720)]
internal sealed class OnboardingScreen(
    [PersistentState("onboarding", "brain-state")] IPersistentState<OnboardingState> state,
    IGrainSignalSink? signalSink = null,
    ILocalFolderLeaseBroker? leaseBroker = null)
    : Screen<OnboardingState>(state), IOnboardingScreen
{
    private static readonly ComboBoxOption[] CuratedModelOptions =
        OfficialModelCatalog.CuratedDownloads
            .Select(static m =>
            {
                var bytes = m.Artifacts.Sum(static a => Math.Max(0L, a.Bytes));
                var sizeLabel = bytes >= 1024L * 1024L * 1024L
                    ? $"{bytes / (1024d * 1024d * 1024d):0.#} GB"
                    : $"{Math.Max(1d, bytes / (1024d * 1024d)):0} MB";
                return new ComboBoxOption(m.Id.Value, $"{m.DisplayName} ({sizeLabel})");
            })
            .ToArray();

    public static SoftwareAppPackage Bundle => SoftwareAppPackage.FromScreen<OnboardingScreen>(
        "onboarding",
        "2.0.0",
        description: "Full-stage 4-step macOS-style Day-0 Setup Assistant with living mascots, orbital intelligence defaults, sovereign custody, and pre-installed software showcase.",
        operations:
        [
            new("start-local", "Download and activate the selected private local AI model."),
            new("use-detected", "Bind an already-installed Ollama, LM Studio, or Foundry Local model."),
            new("open-cloud", "Open PIN-Vault to connect a cloud AI provider."),
            new("finish", "Persist companion identity, model selection, and enter IntoChat."),
        ]);

    public override async Task OnActivateAsync(CancellationToken cancellationToken)
    {
        await base.OnActivateAsync(cancellationToken);
        await HydrateFromRuntimeAsync(cancellationToken);
    }

    protected override View Render(OnboardingState s)
    {
        var step = Math.Clamp(s.CurrentStep, 1, 5);
        var mascot = MascotCatalog.Find(s.MascotId);
        var companionName = string.IsNullOrWhiteSpace(s.CompanionName) ? mascot.DefaultName : s.CompanionName.Trim();

        Node? backAction = step > 1
            ? new Button("btn:onboarding-back", "← Back", Variant: ButtonVariant.Ghost).Sends(new OnboardingGoStep(step - 1))
            : null;

        Node nextAction = step switch
        {
            1 => new Button("btn:onboarding-next-1", "Continue →", Variant: ButtonVariant.Primary).Sends(new OnboardingGoStep(2)),
            2 => new Button("btn:onboarding-next-2", "Continue →", Variant: ButtonVariant.Primary).Sends(new OnboardingGoStep(3)),
            3 => new Button("btn:onboarding-next-3", "Continue →", Variant: ButtonVariant.Primary).Sends(new OnboardingGoStep(4)),
            4 => new Button("btn:onboarding-reject-agreements", "I Reject All Agreements →", Variant: ButtonVariant.Primary).Sends(new OnboardingRejectAgreements()),
            _ => new Button("btn:onboarding-finish", $"Start Chatting with {companionName} →", Variant: ButtonVariant.Primary).Sends(new OnboardingFinish()),
        };

        var stepContent = step switch
        {
            1 => RenderStep1Welcome(s, mascot),
            2 => RenderStep2Capabilities(s, mascot, companionName),
            3 => RenderStep3FileAccess(s, mascot),
            4 => RenderStep4Sovereignty(mascot),
            _ => RenderStep5SuiteAndLaunch(s, mascot, companionName),
        };

        return new View(
            "Welcome to IntoChat",
            new StepFlow(
                Key: "stepflow:onboarding",
                CurrentStep: step,
                TotalSteps: 5,
                BrandLabel: "IntoChat",
                BrandMonogram: "IC|",
                StepLabel: $"Step {step} of 5",
                FooterNote: "100% private · local-first",
                MaxContentWidth: 820,
                TopAction: new Button("btn:onboarding-skip", "Skip for now", Variant: ButtonVariant.Ghost).Sends(new OnboardingSkip()).WithSize(ControlSize.Sm).SkipTabStop(),
                BackAction: backAction,
                NextAction: nextAction,
                Content: stepContent));
    }

    private Node RenderStep1Welcome(OnboardingState s, MascotEntry mascot)
    {
        var prevMascot = MascotCatalog.Step(mascot.Id, -1);
        var nextMascot = MascotCatalog.Step(mascot.Id, +1);
        var activeIdx = Array.FindIndex(MascotCatalog.All, m => string.Equals(m.Id, mascot.Id, StringComparison.OrdinalIgnoreCase));
        if (activeIdx < 0) { activeIdx = 0; }

        var nameFields = new Column([
            Layout.Grid(
                2,
                Space.Md,
                new TextBox(
                    "textbox:companion-name",
                    "Companion Name",
                    Value: s.CompanionName,
                    Placeholder: mascot.DefaultName,
                    LiveChange: true).Sends(new OnboardingSetCompanionName()),
                new TextBox(
                    "textbox:owner-name",
                    "Your Name",
                    Value: s.OwnerName,
                    Placeholder: "Owner",
                    LiveChange: true).Sends(new OnboardingSetOwnerName())),
        ]) { MaxWidth = 520 };

        return new Column([
            new Lottie("lottie:welcome-hero", "assets/lottie/welcome_intochat.lottie", StateMarker: "intro", Width: 340, Height: 48, Loop: false, SemanticsLabel: "Welcome to IntoChat"),
            new Heading("Welcome to IntoChat", 1, "Choose your living companion and give them a name."),
            new Row([
                new Badge("Private Local Memory", Tone: "neutral"),
                new Badge("Zero-Markup BYO & Local AI", Tone: "neutral"),
                new Badge("Built-In ArtCraft Studios", Tone: "neutral"),
            ]) { Justify = "center", Gap = 8 },
            new MascotStage(
                Key: $"mascot-stage:{mascot.Id}",
                ActiveMascotId: mascot.Id,
                LottieAsset: mascot.LottieAsset,
                StateMarker: "idle",
                Caption: $"{mascot.DefaultName} · {mascot.Tagline}",
                HaloSize: 156,
                TotalItems: MascotCatalog.All.Length,
                ActiveIndex: activeIdx,
                PrevLottieAsset: prevMascot.LottieAsset,
                NextLottieAsset: nextMascot.LottieAsset,
                OnPrev: Sends(new OnboardingStepMascot(-1)),
                OnNext: Sends(new OnboardingStepMascot(+1))),
            nameFields,
        ]) { Align = "center", Gap = 18 };
    }

    private Node RenderStep2Capabilities(OnboardingState s, MascotEntry mascot, string companionName)
    {
        var selectedModelId = !string.IsNullOrWhiteSpace(s.SelectedModelId)
            ? s.SelectedModelId
            : !string.IsNullOrWhiteSpace(s.RecommendedModelId)
                ? s.RecommendedModelId
                : OfficialModelCatalog.CuratedDownloads.FirstOrDefault()?.Id.Value ?? string.Empty;

        var selectedDisplay = CuratedModelOptions
            .FirstOrDefault(o => string.Equals(o.Id, selectedModelId, StringComparison.OrdinalIgnoreCase))?.Label
            ?? (string.IsNullOrWhiteSpace(selectedModelId) ? "Auto-Matched Local LLM" : selectedModelId);

        var detected = s.DetectedExternalModels ?? [];
        var primaryActions = new List<Node>
        {
            new Select(
                "select:onboarding-model",
                "Primary LLM",
                selectedModelId,
                CuratedModelOptions,
                Sends(new SelectOnboardingModel())),
            new Row([
                new Button(
                    "btn:onboarding-start-local",
                    "Start Private Local AI",
                    Variant: ButtonVariant.Primary).Sends(new StartLocalOnboarding(selectedModelId)),
                new Button(
                    "btn:onboarding-open-cloud",
                    "Connect Cloud / BYOK",
                    Variant: ButtonVariant.Secondary).Sends(new OpenCloudOnboarding()),
            ]) { Justify = "center", Gap = 10 },
        };

        if (detected.Length > 0)
        {
            var firstDetected = detected[0];
            primaryActions.Add(Layout.Panel(
                "panel:detected-local",
                surface: SurfaceKind.Recessed,
                padding: 12,
                children:
                [
                    new Row([
                        new Text($"Detected {detected.Length} local model(s): {string.Join(", ", detected.Take(3))}") { Tone = "muted" },
                        new Button(
                            "btn:onboarding-use-detected",
                            "Use Existing Local Models (0 MB · Instant)",
                            Variant: ButtonVariant.Soft).Sends(new UseDetectedLocalModel(firstDetected)).WithSize(ControlSize.Sm),
                    ]) { Extents = [1, 0], Gap = 10 },
                ]));
        }

        var children = new List<Node>
        {
            new Heading($"{companionName}'s capabilities", 1, "Pre-configured with recommended defaults. Choose your primary brain below."),
            new Row([
                new StatusPill(s.Completed ? StatusKind.Done : s.IsStarting ? StatusKind.Working : StatusKind.Idle, s.Completed ? "Ready" : s.IsStarting ? "Starting…" : "Setup Needed"),
                new Badge(s.HardwareSummary, Tone: "neutral"),
            ]) { Justify = "center", Gap = 8 },
            new MascotStage(
                Key: $"mascot-orbital:{mascot.Id}",
                ActiveMascotId: mascot.Id,
                LottieAsset: mascot.LottieAsset,
                StateMarker: "thinking",
                HaloSize: 112,
                TotalItems: 0,
                OrbitalNodes:
                [
                    new MascotOrbitalNode("cap:llm", "PRIMARY LLM · READY", selectedDisplay, s.HardwareSummary, Highlight: true, Checked: false),
                    new MascotOrbitalNode("cap:talk", "VOICE-TO-VOICE", "Cascaded Local · Auto", "CPU ONNX · Zero GPU contention"),
                    new MascotOrbitalNode("cap:stt", "SPEECH-TO-TEXT", "Moonshine · CPU ONNX", "Instant local voice transcription"),
                    new MascotOrbitalNode("cap:tts", "TEXT-TO-SPEECH", "Kokoro 82M · CPU ONNX", "Natural on-device voice synthesis"),
                    new MascotOrbitalNode("cap:embed", "EMBEDDINGS", "Arctic Embed v2 · 256-D", "Private semantic memory & search"),
                ]),
            new Column([
                Layout.Panel(
                    "panel:primary-brain",
                    surface: SurfaceKind.Elevated,
                    padding: 16,
                    children: [.. primaryActions]),
            ]) { MaxWidth = 600 },
        };

        if (!string.IsNullOrWhiteSpace(s.StatusMessage))
        {
            children.Add(new StatusPill(s.Completed ? StatusKind.Done : StatusKind.Idle, s.StatusMessage));
        }

        return new Column([.. children]) { Align = "center", Gap = 16 };
    }

    private static Node RenderStep3FileAccess(OnboardingState s, MascotEntry mascot)
    {
        var isFullLocal = !string.Equals(s.FileAccessScope, "selected-folders", StringComparison.OrdinalIgnoreCase);
        var foldersText = s.SelectedFolders is { Length: > 0 }
            ? string.Join(", ", s.SelectedFolders)
            : "Downloads (add or remove folders anytime in IntoChat Files or Settings)";

        var cards = new List<Node>
        {
            new SettingSection(
                Key: "section:onboarding-file-access",
                Eyebrow: "PC File Access Scope",
                Children:
                [
                    new SettingRow(
                        Key: "row:access-full-local",
                        Title: "Full Local PC Access (All Drives · Recommended)",
                        Description: "Access all local drives (C:\\, D:\\, E:\\) privately on-device. System secrets (~/.intochat, .ssh, vaults) are always blocked by HardDenyList.",
                        Control: new Button(
                            "btn:access-full-local",
                            isFullLocal ? "Selected" : "Choose Full Access",
                            Variant: isFullLocal ? ButtonVariant.Primary : ButtonVariant.Secondary)
                            .Sends(new OnboardingSetFileAccessScope("full-local"))
                            .WithSize(ControlSize.Sm)
                            .WithTabIndex(0)),
                    new SettingRow(
                        Key: "row:access-selected-folders",
                        Title: "Selected Folders Only",
                        Description: $"Restrict IntoChat and Assistant to approved folders: {foldersText}. Assistant will ask your confirmation before accessing anything outside.",
                        Control: new Button(
                            "btn:access-selected-folders",
                            !isFullLocal ? "Selected" : "Choose Selected Folders",
                            Variant: !isFullLocal ? ButtonVariant.Primary : ButtonVariant.Secondary)
                            .Sends(new OnboardingSetFileAccessScope("selected-folders"))
                            .WithSize(ControlSize.Sm)
                            .WithTabIndex(1),
                        ShowDivider: false),
                ]),
            new Banner(
                "banner:cloud-privacy-notice",
                "Cloud Model Privacy Notice: Local models keep every file 100% on your PC. If you switch to a Cloud / BYOK model, IntoChat will notify you that files referenced in chat may leave your device.",
                Tone: "warning"),
        };

        if (!isFullLocal)
        {
            cards.Add(new Row([
                new Button(
                    "btn:onboarding-manage-folders",
                    "Manage Folders in IntoChat Files",
                    Intent: new Intent(IntentKind.OpenWindow, "files"),
                    Variant: ButtonVariant.Secondary,
                    Icon: "folder-open").WithSize(ControlSize.Sm),
            ]) { Justify = "center" });
        }

        return new Column([
            new MascotStage(
                Key: $"mascot-files:{mascot.Id}",
                ActiveMascotId: mascot.Id,
                LottieAsset: mascot.LottieAsset,
                StateMarker: "idle",
                HaloSize: 108,
                TotalItems: 0),
            new Heading("Choose where IntoChat can access your files", 1, "Because IntoChat runs 100% locally, Full PC Access is enabled by default — or restrict to selected folders."),
            new Column([.. cards]) { MaxWidth = 640, Gap = 12 },
        ]) { Align = "center", Gap = 16 };
    }

    private static Node RenderStep4Sovereignty(MascotEntry mascot)
    {
        return new Column([
            new MascotStage(
                Key: $"mascot-custody:{mascot.Id}",
                ActiveMascotId: mascot.Id,
                LottieAsset: mascot.LottieAsset,
                StateMarker: "happy",
                HaloSize: 116,
                TotalItems: 0),
            new Heading("No Terms. No Tracking. Just Yours.", 1, "IntoChat is your private, local-first AI OS. There is no EULA to accept because you own everything."),
            new Column([
                new SettingSection(
                    Key: "section:sovereign-custody",
                    Eyebrow: "Sovereign Custody Guarantees",
                    Children:
                    [
                        new SettingRow(
                            Key: "row:custody-storage",
                            Title: "Local Memory & FastCDC Storage",
                            Description: "Stored privately in ~/.intochat with instant rollback and zero cloud lock-in.",
                            Control: new Badge("Local-First", Tone: "done")),
                        new SettingRow(
                            Key: "row:custody-vault",
                            Title: "Ring-0 PIN-Vault",
                            Description: "Your API keys stay encrypted on this device with zero cloud markup.",
                            Control: new Badge("Zero Markup", Tone: "accent")),
                        new SettingRow(
                            Key: "row:custody-telemetry",
                            Title: "Zero Telemetry & Zero Accounts",
                            Description: "Works offline and with any local or BYOK model. No forced agreements.",
                            Control: new Badge("100% Yours", Tone: "done")),
                    ]),
            ]) { MaxWidth = 620 },
        ]) { Align = "center", Gap = 18 };
    }

    private Node RenderStep5SuiteAndLaunch(OnboardingState s, MascotEntry mascot, string companionName)
    {
        var suiteGrid = Layout.Grid(
            3,
            Space.Sm,
            BuildSuiteCard("suite:chat", "assets/icons/apps/chat.png", "Chat & Memory", "Private local memory & living companion"),
            BuildSuiteCard("suite:artcraft", "assets/brands/artcraft/figcraft.png", "ArtCraft Studios", "FigCraft · GridCraft · EffectCraft · FilmCraft"),
            BuildSuiteCard("suite:files", "assets/icons/apps/files.png", "IntoChat Files", "Local PC · Workspace · Drive · Cloud · Mesh"),
            BuildSuiteCard("suite:notes", "assets/icons/apps/notes.png", "Notes & Voice", "CPU voice transcription & semantic notes"),
            BuildSuiteCard("suite:tasks", "assets/icons/apps/tasks.png", "Tasks & Calendar", "Private local tasks, reminders & schedule"),
            BuildSuiteCard("suite:skills", "assets/icons/apps/marketplace.png", "Skills & Tools", "Local System-1 skills & MCP integrations"));

        var children = new List<Node>
        {
            new MascotStage(
                Key: $"mascot-ready:{mascot.Id}",
                ActiveMascotId: mascot.Id,
                LottieAsset: mascot.LottieAsset,
                StateMarker: "happy",
                HaloSize: 104,
                TotalItems: 0),
            new Heading($"{companionName} is ready", 1, "Stored privately in ~/.intochat · Local SQLite + Ring-0 Secret Vault · Zero telemetry"),
            suiteGrid,
            new Column([
                Layout.Panel(
                    "panel:floating-companion-opt",
                    surface: SurfaceKind.Recessed,
                    padding: 12,
                    children:
                    [
                        new SettingRow(
                            Key: "row:onboarding-orb",
                            Title: "Show floating desktop companion",
                            Description: $"Keep {companionName} docked on your desktop for instant voice & quick actions.",
                            Control: new Toggle("toggle:onboarding-orb", "Enabled", s.ShowFloatingCompanion, Sends(new OnboardingToggleFloatingCompanion())),
                            ShowDivider: false),
                    ]),
            ]) { MaxWidth = 500 },
        };

        if (!string.IsNullOrWhiteSpace(s.StatusMessage))
        {
            children.Add(new StatusPill(s.Completed ? StatusKind.Done : StatusKind.Idle, s.StatusMessage));
        }

        return new Column([.. children]) { Align = "center", Gap = 16 };
    }

    private static Node BuildSuiteCard(string key, string iconAsset, string title, string subtitle)
        => Layout.Panel(
            key,
            surface: SurfaceKind.Elevated,
            padding: 14,
            children:
            [
                new Row([
                    new BrandIcon($"{key}:icon", iconAsset, Size: 32, IsAppTile: true),
                    new Heading(title, 3, subtitle),
                ]) { Extents = [0, 1], Gap = 10 },
            ]);

    [On]
    public Task On(OnboardingGoStep msg)
        => Show(State with { CurrentStep = Math.Clamp(msg.Step, 1, 5) });

    [On]
    public Task On(OnboardingStepMascot msg)
    {
        var currentMascot = MascotCatalog.Find(State.MascotId);
        var nextMascot = MascotCatalog.Step(State.MascotId, msg.Delta == 0 ? 1 : msg.Delta);
        var nextName = string.IsNullOrWhiteSpace(State.CompanionName)
            || string.Equals(State.CompanionName.Trim(), currentMascot.DefaultName, StringComparison.OrdinalIgnoreCase)
            ? nextMascot.DefaultName
            : State.CompanionName;
        return Show(State with { MascotId = nextMascot.Id, CompanionName = nextName });
    }

    [On]
    public Task On(OnboardingSelectMascot msg)
    {
        var currentMascot = MascotCatalog.Find(State.MascotId);
        var nextMascot = MascotCatalog.Find(msg.MascotId);
        var nextName = string.IsNullOrWhiteSpace(State.CompanionName)
            || string.Equals(State.CompanionName.Trim(), currentMascot.DefaultName, StringComparison.OrdinalIgnoreCase)
            ? nextMascot.DefaultName
            : State.CompanionName;
        return Show(State with { MascotId = nextMascot.Id, CompanionName = nextName });
    }

    [On]
    public Task On(OnboardingSetCompanionName msg)
        => Show(State with { CompanionName = msg.Value ?? string.Empty });

    [On]
    public Task On(OnboardingSetOwnerName msg)
        => Show(State with { OwnerName = msg.Value ?? string.Empty });

    [On]
    public Task On(OnboardingSelectMode msg)
        => Show(State with { IntelligenceMode = string.IsNullOrWhiteSpace(msg.Value) ? "local" : msg.Value.Trim().ToLowerInvariant() });

    [On]
    public Task On(OnboardingToggleCustomizeModels _)
        => Show(State with { CustomizeModelsExpanded = !State.CustomizeModelsExpanded });

    [On]
    public Task On(OnboardingToggleFloatingCompanion _)
        => Show(State with { ShowFloatingCompanion = !State.ShowFloatingCompanion });

    [On]
    public Task On(OnboardingRejectAgreements _)
        => Show(State with { AgreementsRejected = true, CurrentStep = 5 });

    [On]
    public async Task On(OnboardingSetFileAccessScope msg)
    {
        var normalized = string.Equals(msg.Value?.Trim(), "selected-folders", StringComparison.OrdinalIgnoreCase)
            ? "selected-folders"
            : "full-local";
        var scope = normalized == "selected-folders" ? LocalAccessScope.SelectedFolders : LocalAccessScope.FullLocal;
        if (IsAttached && leaseBroker is not null)
        {
            try { await leaseBroker.SetScopeAsync(Id.Brain, scope); }
            catch (Exception ex) when (ex is not OperationCanceledException) { _ = ex; }
        }

        await Show(State with { FileAccessScope = normalized });
    }

    [On]
    public Task On(SelectOnboardingModel msg)
    {
        var value = (msg.Value ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            return Task.CompletedTask;
        }

        return Show(State with { SelectedModelId = value });
    }

    [On]
    public async Task On(StartLocalOnboarding msg)
    {
        var selected = !string.IsNullOrWhiteSpace(msg.ModelId)
            ? msg.ModelId.Trim()
            : !string.IsNullOrWhiteSpace(State.SelectedModelId)
                ? State.SelectedModelId.Trim()
                : !string.IsNullOrWhiteSpace(State.RecommendedModelId)
                    ? State.RecommendedModelId.Trim()
                    : OfficialModelCatalog.CuratedDownloads.FirstOrDefault()?.Id.Value ?? string.Empty;

        if (IsAttached && selected.Length > 0)
        {
            try
            {
                await ResolveContract<IModelProvisioner>(new NeuronId(Id.Brain, IModelProvisioner.TypeName, IModelProvisioner.DefaultKey))
                    .EnsureInstalledAsync(new ModelId(selected), promoteRoleWhenReady: true);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        IntoChatTelemetry.OnboardingPathSelected.Add(1, new KeyValuePair<string, object?>("path", "local_download"));
        IntoChatTelemetry.OnboardingCompleted.Add(1, new KeyValuePair<string, object?>("path", "local_download"));
        await MarkUserSettingsOnboardingCompletedAsync();

        await Show(State with
        {
            SelectedModelId = selected,
            IsStarting = true,
            Completed = true,
            StatusMessage = selected.Length > 0
                ? $"Starting private local AI ({selected})…"
                : "Starting private local AI…",
        });
    }

    [On]
    public async Task On(UseDetectedLocalModel msg)
    {
        var modelId = !string.IsNullOrWhiteSpace(msg.ModelId)
            ? msg.ModelId.Trim()
            : State.DetectedExternalModels?.FirstOrDefault() ?? string.Empty;

        if (IsAttached && modelId.Length > 0)
        {
            try
            {
                var registry = ResolveContract<IModelRegistry>(new NeuronId(Id.Brain, IModelRegistry.TypeName, IModelRegistry.DefaultKey));
                await registry.BindRoleAsync(ModelRole.Medium, new ModelId(modelId));
                await registry.SelectRouterModelAsync(modelId);
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        IntoChatTelemetry.OnboardingPathSelected.Add(1, new KeyValuePair<string, object?>("path", "existing_runtime"));
        IntoChatTelemetry.OnboardingCompleted.Add(1, new KeyValuePair<string, object?>("path", "existing_runtime"));
        await MarkUserSettingsOnboardingCompletedAsync();

        await Show(State with
        {
            SelectedModelId = modelId,
            IsStarting = false,
            Completed = true,
            StatusMessage = modelId.Length > 0
                ? $"Using existing local model ({modelId})."
                : "Using existing local runtime.",
        });
    }

    [On]
    public async Task On(OpenCloudOnboarding msg)
    {
        _ = msg;

        if (IsAttached)
        {
            try
            {
                await ResolveContract<ISecureVaultWindowScreen>(new NeuronId(Id.Brain, "app.vault-prompt", "default"))
                    .Dispatch(ScreenCommands.Sends(new OpenVaultPromptSignal(Section: "settings/vault")));
            }
            catch (Exception ex) when (ex is not OperationCanceledException)
            {
                _ = ex;
            }
        }

        IntoChatTelemetry.OnboardingPathSelected.Add(1, new KeyValuePair<string, object?>("path", "cloud_byok"));
        IntoChatTelemetry.OnboardingCompleted.Add(1, new KeyValuePair<string, object?>("path", "cloud_byok"));
        await MarkUserSettingsOnboardingCompletedAsync();

        await Show(State with
        {
            IsStarting = false,
            Completed = true,
            StatusMessage = "Opened PIN-Vault for Cloud / BYOK setup.",
        });
    }

    [On]
    public async Task On(OnboardingFinish _)
    {
        var mascot = MascotCatalog.Find(State.MascotId);
        var companionName = string.IsNullOrWhiteSpace(State.CompanionName) ? mascot.DefaultName : State.CompanionName.Trim();
        var ownerName = string.IsNullOrWhiteSpace(State.OwnerName) ? "Owner" : State.OwnerName.Trim();

        await PersistIdentityAndCompanionAsync(mascot.Id, companionName, ownerName, State.ShowFloatingCompanion);
        await MarkUserSettingsOnboardingCompletedAsync();
        await PublishOnboardingCompleteAsync();

        IntoChatTelemetry.OnboardingCompleted.Add(1, new KeyValuePair<string, object?>("path", "wizard_finish"));
        await Show(State with
        {
            Completed = true,
            StatusMessage = $"{companionName} is ready.",
        });
    }

    [On]
    public async Task On(OnboardingSkip _)
    {
        await MarkUserSettingsOnboardingCompletedAsync();
        await PublishOnboardingCompleteAsync();
        await Show(State with { Completed = true, StatusMessage = "Onboarding skipped." });
    }

    private async Task PersistIdentityAndCompanionAsync(string mascotId, string companionName, string ownerName, bool orbEnabled)
    {
        if (!IsAttached) { return; }
        try
        {
            var settings = ResolveContract<IUserSettings>(new NeuronId(Id.Brain, "os.settings", IUserSettings.DefaultKey));
            await settings.Patch(new PreferencesPatch(DisplayName: ownerName, AssistantName: companionName));
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }

        try
        {
            var companion = ResolveContract<ICompanion>(new NeuronId(Id.Brain, "os.companion", ICompanion.DefaultKey));
            await companion.SelectMascot(mascotId);
            await companion.SetEnabled(orbEnabled);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }
    }

    private async Task PublishOnboardingCompleteAsync()
    {
        var sink = signalSink ?? Services?.GetService<IGrainSignalSink>();
        if (sink is null) { return; }
        try
        {
            await sink.PublishAsync(
                new NeuronId(Id.Brain, "app.onboarding", "default"),
                new WindowOpenRequested("onboarding:complete", null, PopOut: false),
                ephemeral: true,
                CancellationToken.None);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }
    }

    private async Task MarkUserSettingsOnboardingCompletedAsync()
    {
        if (!IsAttached)
        {
            return;
        }

        try
        {
            await ResolveContract<IUserSettings>(new NeuronId(Id.Brain, "os.settings", IUserSettings.DefaultKey))
                .SetOnboardingCompleted(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }
    }

    private async Task HydrateFromRuntimeAsync(CancellationToken ct)
    {
        if (!IsAttached)
        {
            return;
        }

        var next = State;
        try
        {
            var hw = await ResolveContract<IModelProvisioner>(new NeuronId(Id.Brain, IModelProvisioner.TypeName, IModelProvisioner.DefaultKey))
                .ProbeHardwareAsync(ct);
            var ramGb = Math.Round(hw.RamBytes / (1024d * 1024d * 1024d), 1);
            var accels = hw.Accelerators is { Length: > 0 } ? string.Join(", ", hw.Accelerators) : "Cpu";
            var recommended = RecommendForHardware(hw);
            next = next with
            {
                HardwareSummary = $"{ramGb:0.#} GB RAM · {accels} · Tier {hw.RecommendedTier}",
                RecommendedModelId = recommended,
                SelectedModelId = string.IsNullOrWhiteSpace(next.SelectedModelId) ? recommended : next.SelectedModelId,
            };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }

        try
        {
            var snap = await ResolveContract<IModelRegistry>(new NeuronId(Id.Brain, IModelRegistry.TypeName, IModelRegistry.DefaultKey))
                .ReadRouterAsync(ct);
            var detected = (snap.LocalRuntimes ?? [])
                .Where(static r => r.IsAvailable && r.Models is { Length: > 0 })
                .SelectMany(static r => r.Models.Select(static m => string.IsNullOrWhiteSpace(m.ModelId) ? m.DisplayName : m.ModelId))
                .Where(static id => !string.IsNullOrWhiteSpace(id))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToArray();
            next = next with { DetectedExternalModels = detected };
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _ = ex;
        }

        if (next != State)
        {
            await Show(next);
        }
    }

    internal static string RecommendForHardware(HardwareCapabilityProfile hw)
    {
        var memoryBudget = Math.Max(hw.VramBytes, hw.RamBytes / 2);
        var fitting = OfficialModelCatalog.CuratedDownloads
            .Where(m => m.MinVramOrUnifiedBytes <= memoryBudget)
            .OrderByDescending(static m => m.MinVramOrUnifiedBytes)
            .FirstOrDefault();

        return fitting?.Id.Value
            ?? OfficialModelCatalog.CuratedDownloads.FirstOrDefault()?.Id.Value
            ?? string.Empty;
    }
}
