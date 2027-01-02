using IntoChat.Sdk.AI.Manifests;
using IntoChat.Sdk.UI;
using IntoChat.Sdk.UI.Controls;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Theme;

namespace IntoChat.Software.Settings.Internal.Panes;

internal static class OnboardingViewBuilder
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

    internal static View Build(OnboardingState s)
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

    private static Node RenderStep1Welcome(OnboardingState s, MascotEntry mascot)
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
                    LiveChange: true).Sends(new OnboardingSetCompanionName()).WithAutoFocus().WithTabIndex(0),
                new TextBox(
                    "textbox:owner-name",
                    "Your Name",
                    Value: s.OwnerName,
                    Placeholder: "Owner",
                    LiveChange: true).Sends(new OnboardingSetOwnerName()).WithTabIndex(1)),
        ])
        { MaxWidth = 520 };

        return new Column([
            new Lottie(
                "lottie:welcome-hero",
                "assets/lottie/welcome_intochat.lottie",
                StateMarker: "intro",
                LoopMarker: "cursor_blink",
                AdaptThemeColors: true,
                Width: 420,
                Height: 64,
                Loop: false,
                SemanticsLabel: "Welcome to IntoChat"),
            new Text("Choose your living companion and give them a name.") { Tone = "muted" },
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
                OnPrev: ScreenCommands.Sends(new OnboardingStepMascot(-1)),
                OnNext: ScreenCommands.Sends(new OnboardingStepMascot(+1)),
                AdaptThemeColors: true),
            nameFields,
        ])
        { Align = "center", Gap = 18 };
    }

    private static Node RenderStep2Capabilities(OnboardingState s, MascotEntry mascot, string companionName)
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
                ScreenCommands.Sends(new SelectOnboardingModel())),
            new Row([
                new Button(
                    "btn:onboarding-start-local",
                    "Start Private Local AI",
                    Enabled: !s.IsStarting,
                    Variant: ButtonVariant.Primary,
                    Loading: s.IsStarting).Sends(new StartLocalOnboarding(selectedModelId)),
                new Button(
                    "btn:onboarding-open-cloud",
                    "Connect Cloud / BYOK",
                    Intent: new Intent(IntentKind.OpenWindow, "vault-prompt"),
                    Variant: ButtonVariant.Secondary,
                    Icon: "shield-check"),
            ]) { Justify = "center", Gap = 10 },
            new TextBox(
                Key: "textbox:onboarding-spark-endpoint",
                Label: "Connect IntoChat Spark / Private Server (Optional)",
                Value: s.SparkEndpointUrl,
                Placeholder: "http://192.168.50.38:8000/v1",
                OnSubmit: ScreenCommands.Sends(new ConnectSparkOnboarding())),
        };

        if (s.IsStarting)
        {
            primaryActions.Add(new ProgressBar(
                Key: "progress:onboarding-setup",
                Value: null,
                Label: s.StatusMessage ?? "Installing local AI model…",
                Tone: "accent"));
        }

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
                            Enabled: !s.IsStarting,
                            Variant: ButtonVariant.Soft).Sends(new UseDetectedLocalModel(firstDetected)).WithSize(ControlSize.Sm),
                    ]) { Extents = [1, 0], Gap = 10 },
                ]));
        }

        var statusKind = s.Completed
            ? StatusKind.Done
            : s.IsStarting
                ? StatusKind.Working
                : !string.IsNullOrWhiteSpace(s.ErrorMessage)
                    ? StatusKind.Error
                    : StatusKind.Idle;
        var statusLabel = s.Completed
            ? "Ready"
            : s.IsStarting
                ? "Starting…"
                : !string.IsNullOrWhiteSpace(s.ErrorMessage)
                    ? "Setup Failed"
                    : "Setup Needed";

        var statusRowChildren = new List<Node>
        {
            new StatusPill(statusKind, statusLabel),
            new Badge(s.HardwareSummary, Tone: s.HardwareProbeFailed ? "warning" : "neutral"),
        };
        if (s.HardwareProbeFailed)
        {
            statusRowChildren.Add(
                new Button(
                    "btn:onboarding-retry-hardware",
                    "Retry",
                    Variant: ButtonVariant.Ghost).Sends(new RetryHardwareProbe()).WithSize(ControlSize.Sm));
        }

        var children = new List<Node>
        {
            new Heading($"{companionName}'s capabilities", 1, "Pre-configured with recommended defaults. Choose your primary brain below."),
            new Row([.. statusRowChildren]) { Justify = "center", Gap = 8 },
        };

        if (!string.IsNullOrWhiteSpace(s.ErrorMessage))
        {
            children.Add(new Column([
                new Banner(
                    Key: "banner:onboarding-error",
                    Title: "Setup could not complete",
                    Message: s.ErrorMessage,
                    Tone: "error",
                    Action: new Button(
                        "btn:onboarding-retry",
                        "Retry",
                        Variant: ButtonVariant.Secondary).Sends(new RetryOnboardingSetup()),
                    OnDismiss: ScreenCommands.Sends(new DismissOnboardingError())),
            ])
            { MaxWidth = 600 });
        }

        children.Add(new MascotStage(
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
            ]));
        children.Add(new Column([
            Layout.Panel(
                "panel:primary-brain",
                surface: SurfaceKind.Elevated,
                padding: 16,
                children: [.. primaryActions]),
        ])
        { MaxWidth = 600 });

        if (!string.IsNullOrWhiteSpace(s.StatusMessage))
        {
            children.Add(new StatusPill(s.Completed ? StatusKind.Done : StatusKind.Idle, s.StatusMessage));
        }

        if (s.Completed)
        {
            children.Add(new Row([
                new Button(
                    "btn:onboarding-continue-chat",
                    "Continue to Chat",
                    Intent: new Intent(IntentKind.CloseWindow),
                    Variant: ButtonVariant.Primary),
            ])
            { Justify = "center", Gap = 8 });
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
            ])
            { Justify = "center" });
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
        ])
        { Align = "center", Gap = 16 };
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
        ])
        { Align = "center", Gap = 18 };
    }

    private static Node RenderStep5SuiteAndLaunch(OnboardingState s, MascotEntry mascot, string companionName)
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
                TotalItems: 0,
                DockedExternally: s.ShowFloatingCompanion,
                DockedCaption: s.ShowFloatingCompanion ? $"{companionName} is floating on your desktop" : null),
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
                            Control: new Toggle("toggle:onboarding-orb", "Enabled", s.ShowFloatingCompanion, ScreenCommands.Sends(new OnboardingToggleFloatingCompanion())),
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
}
