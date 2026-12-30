using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Settings.Contracts;
using IntoChat.Software.Settings.Internal.Panes;
using IntoChat.Testing;
using Xunit;

namespace IntoChat.Software.Settings.Specs;

public sealed class OnboardingScreenFacts
{
    [Fact]
    public async Task OnboardingScreen_Step1_Renders_Welcome_Lottie_Mascot_Carousel_And_Name_Inputs()
    {
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>("default");
        var view = await screen.Open();
        Assert.NotNull(view);
        var json = view.View.GetRawText();

        Assert.Contains("Welcome to IntoChat", json, StringComparison.Ordinal);
        Assert.Contains("assets/lottie/welcome_intochat.lottie", json, StringComparison.Ordinal);
        Assert.Contains("\"loopMarker\":\"cursor_blink\"", json, StringComparison.Ordinal);
        Assert.Contains("\"adaptThemeColors\":true", json, StringComparison.Ordinal);
        Assert.Contains("assets/lottie/mascots/ino/ino.lottie", json, StringComparison.Ordinal);
        Assert.Contains("textbox:companion-name", json, StringComparison.Ordinal);
        Assert.Contains("textbox:owner-name", json, StringComparison.Ordinal);

        await screen.Dispatch(ScreenCommands.Sends(new OnboardingStepMascot(1)));
        var afterStep = await screen.Open();
        Assert.NotNull(afterStep);
        Assert.Contains("assets/lottie/mascots/sizzy/sizzy.lottie", afterStep.View.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnboardingScreen_Renders_Honest_Choices_With_Zero_Fake_Defaults()
    {
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(2)));
        var view = await screen.Open();
        Assert.NotNull(view);
        var json = view.View.GetRawText();

        Assert.Contains("Welcome to IntoChat", json, StringComparison.Ordinal);
        Assert.Contains("Start Private Local AI", json, StringComparison.Ordinal);
        Assert.Contains("Connect Cloud / BYOK", json, StringComparison.Ordinal);
        Assert.Contains("select:onboarding-model", json, StringComparison.Ordinal);
        Assert.Contains("Setup Needed", json, StringComparison.Ordinal);
        Assert.Contains("VOICE-TO-VOICE", json, StringComparison.Ordinal);
        Assert.Contains("SPEECH-TO-TEXT", json, StringComparison.Ordinal);
        Assert.Contains("TEXT-TO-SPEECH", json, StringComparison.Ordinal);
        Assert.Contains("EMBEDDINGS", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Instant Bridge", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task OnboardingScreen_Steps_3_4_And_5_Render_File_Access_Reject_Agreements_And_PreInstalled_Suite()
    {
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>("default");

        // Step 3: PC File Access & Cloud Privacy Notice
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(3)));
        var step3 = await screen.Open();
        Assert.NotNull(step3);
        var json3 = step3.View.GetRawText();
        Assert.Contains("Full Local PC Access (All Drives", json3, StringComparison.Ordinal);
        Assert.Contains("Selected Folders Only", json3, StringComparison.Ordinal);
        Assert.Contains("Cloud Model Privacy Notice", json3, StringComparison.Ordinal);

        // Toggle to Selected Folders Only
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingSetFileAccessScope("selected-folders")));
        var step3Restricted = await screen.Open();
        Assert.NotNull(step3Restricted);
        Assert.Contains("Manage Folders in IntoChat Files", step3Restricted.View.GetRawText(), StringComparison.Ordinal);

        // Step 4: Sovereignty & Custody
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(4)));
        var step4 = await screen.Open();
        Assert.NotNull(step4);
        var json4 = step4.View.GetRawText();
        Assert.Contains("No Terms. No Tracking. Just Yours.", json4, StringComparison.Ordinal);
        Assert.Contains("I Reject All Agreements", json4, StringComparison.Ordinal);

        // Step 5: Suite & Launch
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingRejectAgreements()));
        var step5 = await screen.Open();
        Assert.NotNull(step5);
        var json5 = step5.View.GetRawText();
        Assert.Contains("Ino is ready", json5, StringComparison.Ordinal);
        Assert.Contains("\"dockedExternally\":true", json5, StringComparison.Ordinal);
        Assert.Contains("Ino is floating on your desktop", json5, StringComparison.Ordinal);

        // Toggle floating companion OFF -> MascotStage docks back in-window
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingToggleFloatingCompanion()));
        var step5Docked = await screen.Open();
        Assert.NotNull(step5Docked);
        Assert.Contains("\"dockedExternally\":false", step5Docked.View.GetRawText(), StringComparison.Ordinal);

        // Toggle floating companion ON -> MascotStage steps back out
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingToggleFloatingCompanion()));
        var step5Reopened = await screen.Open();
        Assert.NotNull(step5Reopened);
        Assert.Contains("\"dockedExternally\":true", step5Reopened.View.GetRawText(), StringComparison.Ordinal);

        // Step 5 -> Step 4 recalls companion (OnboardingScreen calls ICompanion.Configure atomically)
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(4)));
        var backToStep4 = await screen.Open();
        Assert.NotNull(backToStep4);
        Assert.Contains("No Terms. No Tracking. Just Yours.", backToStep4.View.GetRawText(), StringComparison.Ordinal);
        Assert.Contains("\"dockedExternally\":false", backToStep4.View.GetRawText(), StringComparison.Ordinal);
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(5)));
        Assert.Contains("ArtCraft Studios", json5, StringComparison.Ordinal);
        Assert.Contains("IntoChat Files", json5, StringComparison.Ordinal);
        Assert.Contains("Start Chatting with Ino", json5, StringComparison.Ordinal);

        await screen.Dispatch(ScreenCommands.Sends(new OnboardingFinish()));
        var done = await screen.Open();
        Assert.NotNull(done);
        Assert.Contains("Ino is ready.", done.View.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnboardingScreen_StartLocalOnboarding_Transitions_To_Completed()
    {
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(2)));
        await screen.Dispatch(ScreenCommands.Sends(new SelectOnboardingModel("qwen3:8b")));
        await screen.Dispatch(ScreenCommands.Sends(new StartLocalOnboarding("qwen3:8b")));

        var view = await screen.Open();
        Assert.NotNull(view);
        var json = view.View.GetRawText();

        Assert.Contains("Ready", json, StringComparison.Ordinal);
        Assert.Contains("Starting private local AI (qwen3:8b)", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnboardingScreen_UseDetectedLocalModel_Transitions_To_Completed()
    {
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(2)));
        await screen.Dispatch(ScreenCommands.Sends(new UseDetectedLocalModel("ollama/qwen3:8b")));

        var view = await screen.Open();
        Assert.NotNull(view);
        var json = view.View.GetRawText();

        Assert.Contains("Ready", json, StringComparison.Ordinal);
        Assert.Contains("Using existing local model (ollama/qwen3:8b).", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnboardingScreen_OpenCloudOnboarding_Transitions_To_Completed()
    {
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(2)));
        await screen.Dispatch(ScreenCommands.Sends(new OpenCloudOnboarding()));

        var view = await screen.Open();
        Assert.NotNull(view);
        var json = view.View.GetRawText();

        Assert.Contains("Ready", json, StringComparison.Ordinal);
        Assert.Contains("Opened PIN-Vault for Cloud / BYOK setup.", json, StringComparison.Ordinal);
    }
}
