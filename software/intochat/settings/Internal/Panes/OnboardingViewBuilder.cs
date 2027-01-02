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
        var step = Math.Clamp(s.CurrentStep, 1, OnboardingState.LastStep);
        var mascot = MascotCatalog.Find(s.MascotId);
        var companionName = string.IsNullOrWhiteSpace(s.CompanionName) ? mascot.DefaultName : s.CompanionName.Trim();

        Node? backAction = step > 1
            ? new Button("btn:onboarding-back", "← Back", Variant: ButtonVariant.Ghost).Sends(new OnboardingGoStep(step - 1))
            : null;

        Node nextAction = step switch
        {
            1 => new Button("btn:onboarding-next-1", "Continue →", Variant: ButtonVariant.Primary).Sends(new OnboardingGoStep(2)),
            2 => new Button("btn:onboarding-next-2", "Continue →", Variant: ButtonVariant.Primary).Sends(new OnboardingGoStep(3)),
            _ => new Button("btn:onboarding-finish", $"Start Chatting with {companionName} →", Variant: ButtonVariant.Primary).Sends(new OnboardingFinish()),
        };

        var stepContent = step switch
        {
            1 => RenderStep1Welcome(s, mascot),
            2 => RenderStep2Answers(s),
            _ => RenderStep3FileAccess(s, mascot),
        };
        if (!string.IsNullOrWhiteSpace(s.ErrorMessage))
        {
            stepContent = new Column([RenderError(s, step), stepContent]) { Align = "center", Gap = 16 };
        }

        return new View(
            "Welcome to IntoChat",
            new StepFlow(
                Key: "stepflow:onboarding",
                CurrentStep: step,
                TotalSteps: OnboardingState.LastStep,
                BrandLabel: "IntoChat",
                BrandMonogram: "IC|",
                StepLabel: $"Step {step} of {OnboardingState.LastStep}",
                MaxContentWidth: 820,
                TopAction: new Button("btn:onboarding-skip", "Skip for now", Variant: ButtonVariant.Ghost).Sends(new OnboardingSkip()).WithSize(ControlSize.Sm).SkipTabStop(),
                BackAction: backAction,
                NextAction: nextAction,
                Content: stepContent));
    }

    private static Column RenderError(OnboardingState s, int step)
    {
        var retry = step switch
        {
            2 => new Button("btn:onboarding-retry", "Retry", Variant: ButtonVariant.Secondary).Sends(new RetryOnboardingSetup()),
            OnboardingState.LastStep when s.FileAccessScope == OnboardingState.UnknownScope
                => new Button("btn:onboarding-reread-files", "Try again", Variant: ButtonVariant.Secondary).Sends(new OnboardingGoStep(step)),
            _ => null,
        };
        return new Column([
            new Banner(
                Key: "banner:onboarding-error",
                Title: "Setup could not complete",
                Message: s.ErrorMessage!,
                Tone: "error",
                Action: retry,
                OnDismiss: ScreenCommands.Sends(new DismissOnboardingError())),
        ])
        { MaxWidth = 600 };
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
                    "Assistant Name",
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
            new Text("Choose your assistant and give it a name.") { Tone = "muted" },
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

    private static Node RenderStep2Answers(OnboardingState s)
    {
        var selectedModelId = !string.IsNullOrWhiteSpace(s.SelectedModelId)
            ? s.SelectedModelId
            : !string.IsNullOrWhiteSpace(s.RecommendedModelId)
                ? s.RecommendedModelId
                : OfficialModelCatalog.CuratedDownloads.FirstOrDefault()?.Id.Value ?? string.Empty;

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
                            "Use Existing Model",
                            Enabled: !s.IsStarting,
                            Variant: ButtonVariant.Soft).Sends(new UseDetectedLocalModel(firstDetected)).WithSize(ControlSize.Sm),
                    ]) { Extents = [1, 0], Gap = 10 },
                ]));
        }

        var status = s.IsStarting
            ? new StatusPill(StatusKind.Working, "Starting…")
            : !string.IsNullOrWhiteSpace(s.ErrorMessage)
                ? new StatusPill(StatusKind.Error, "Setup Failed")
                : string.IsNullOrWhiteSpace(s.StatusMessage)
                    ? new StatusPill(StatusKind.Idle, "Setup Needed")
                    : null;

        var statusRowChildren = new List<Node>();
        if (status is not null)
        {
            statusRowChildren.Add(status);
        }

        statusRowChildren.Add(new Badge(s.HardwareSummary, Tone: s.HardwareProbeFailed ? "warning" : "neutral"));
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
            new Heading("Where answers come from", 1, "Use a model on this computer, a cloud provider, or your own server."),
            new Row([.. statusRowChildren]) { Justify = "center", Gap = 8 },
        };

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
            children.Add(new StatusPill(StatusKind.Idle, s.StatusMessage));
        }

        return new Column([.. children]) { Align = "center", Gap = 16 };
    }

    private static Node RenderStep3FileAccess(OnboardingState s, MascotEntry mascot)
    {
        var allFiles = s.FileAccessScope == OnboardingState.FullLocalScope;
        var selectedOnly = s.FileAccessScope == OnboardingState.SelectedFoldersScope;
        var folders = !selectedOnly
            ? "IntoChat can open and change only the folders that you add."
            : s.SelectedFolders is { Length: > 0 }
                ? $"IntoChat can open and change only: {string.Join(", ", s.SelectedFolders)}"
                : "No folder is allowed yet.";

        var cards = new List<Node>
        {
            new SettingSection(
                Key: "section:onboarding-file-access",
                Eyebrow: "File access",
                Children:
                [
                    new SettingRow(
                        Key: "row:access-full-local",
                        Title: "All my files",
                        Description: "IntoChat can open and change the files on this computer.",
                        Control: AccessButton("btn:access-full-local", OnboardingState.FullLocalScope, allFiles).WithTabIndex(0)),
                    new SettingRow(
                        Key: "row:access-selected-folders",
                        Title: "Only folders I allow",
                        Description: folders,
                        Control: AccessButton("btn:access-selected-folders", OnboardingState.SelectedFoldersScope, selectedOnly).WithTabIndex(1),
                        ShowDivider: false),
                ]),
            new Banner(
                "banner:cloud-privacy-notice",
                "When a cloud model answers, the files used in that chat may be sent to its provider.",
                Tone: "warning"),
        };

        if (selectedOnly)
        {
            cards.Add(new Row([
                new Button(
                    "btn:onboarding-manage-folders",
                    "Choose folders in Files",
                    Intent: new Intent(IntentKind.OpenWindow, "files"),
                    Variant: ButtonVariant.Secondary,
                    Icon: "folder-open").WithSize(ControlSize.Sm),
                new Button(
                    "btn:onboarding-refresh-folders",
                    "Refresh list",
                    Variant: ButtonVariant.Ghost).Sends(new OnboardingGoStep(OnboardingState.LastStep)).WithSize(ControlSize.Sm),
            ])
            { Justify = "center", Gap = 8 });
        }

        return new Column([
            new MascotStage(
                Key: $"mascot-files:{mascot.Id}",
                ActiveMascotId: mascot.Id,
                LottieAsset: mascot.LottieAsset,
                StateMarker: "idle",
                HaloSize: 108,
                TotalItems: 0),
            new Heading("Choose which files IntoChat can use", 1, "A choice is saved as soon as you make it."),
            new Column([.. cards]) { MaxWidth = 640, Gap = 12 },
        ])
        { Align = "center", Gap = 16 };
    }

    private static Button AccessButton(string key, string scope, bool selected)
        => new Button(
            key,
            selected ? "Selected" : "Use this",
            Variant: selected ? ButtonVariant.Primary : ButtonVariant.Secondary)
            .Sends(new OnboardingSetFileAccessScope(scope))
            .WithSize(ControlSize.Sm);
}
