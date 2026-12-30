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
        var root = ViewQuery.From(view);

        root.AssertContainsText("Welcome to IntoChat");
        root.SingleByKind("lottie")
            .AssertString("source", "assets/lottie/welcome_intochat.lottie")
            .AssertString("loopMarker", "cursor_blink")
            .AssertBool("adaptThemeColors", true);
        root.Find("mascot-stage:ino")
            .AssertString("lottieAsset", "assets/lottie/mascots/ino/ino.lottie");
        root.AssertHasKey("textbox:companion-name");
        root.AssertHasKey("textbox:owner-name");

        await screen.Dispatch(ScreenCommands.Sends(new OnboardingStepMascot(1)));
        var afterStep = ViewQuery.From(await screen.Open());
        afterStep.Find("mascot-stage:sizzy")
            .AssertString("lottieAsset", "assets/lottie/mascots/sizzy/sizzy.lottie");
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
        var root = ViewQuery.From(await screen.Open());

        root.AssertContainsText("Welcome to IntoChat");
        root.AssertContainsText("Start Private Local AI");
        root.AssertContainsText("Connect Cloud / BYOK");
        root.AssertHasKey("select:onboarding-model");
        root.AssertContainsText("Setup Needed");
        root.AssertContainsText("VOICE-TO-VOICE");
        root.AssertContainsText("SPEECH-TO-TEXT");
        root.AssertContainsText("TEXT-TO-SPEECH");
        root.AssertContainsText("EMBEDDINGS");
        root.AssertDoesNotContainText("Instant Bridge", StringComparison.OrdinalIgnoreCase);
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
        var step3 = ViewQuery.From(await screen.Open());
        step3.AssertContainsText("Full Local PC Access (All Drives");
        step3.AssertContainsText("Selected Folders Only");
        step3.AssertContainsText("Cloud Model Privacy Notice");

        // Toggle to Selected Folders Only
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingSetFileAccessScope("selected-folders")));
        var step3Restricted = ViewQuery.From(await screen.Open());
        step3Restricted.AssertContainsText("Manage Folders in IntoChat Files");

        // Step 4: Sovereignty & Custody
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(4)));
        var step4 = ViewQuery.From(await screen.Open());
        step4.AssertContainsText("No Terms. No Tracking. Just Yours.");
        step4.AssertContainsText("I Reject All Agreements");

        // Step 5: Suite & Launch
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingRejectAgreements()));
        var step5 = ViewQuery.From(await screen.Open());
        step5.AssertContainsText("Ino is ready");
        step5.Find("mascot-ready:ino").AssertBool("dockedExternally", true);
        step5.AssertContainsText("Ino is floating on your desktop");

        // Toggle floating companion OFF -> MascotStage docks back in-window
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingToggleFloatingCompanion()));
        var step5Docked = ViewQuery.From(await screen.Open());
        step5Docked.Find("mascot-ready:ino").AssertBool("dockedExternally", false);

        // Toggle floating companion ON -> MascotStage steps back out
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingToggleFloatingCompanion()));
        var step5Reopened = ViewQuery.From(await screen.Open());
        step5Reopened.Find("mascot-ready:ino").AssertBool("dockedExternally", true);
        step5.AssertContainsText("ArtCraft Studios");
        step5.AssertContainsText("IntoChat Files");
        step5.AssertContainsText("Start Chatting with Ino");

        await screen.Dispatch(ScreenCommands.Sends(new OnboardingFinish()));
        var done = ViewQuery.From(await screen.Open());
        done.AssertContainsText("Ino is ready.");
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

        var root = ViewQuery.From(await screen.Open());
        root.AssertContainsText("Ready");
        root.AssertContainsText("Starting private local AI (qwen3:8b)");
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

        var root = ViewQuery.From(await screen.Open());
        root.AssertContainsText("Ready");
        root.AssertContainsText("Using existing local model (ollama/qwen3:8b).");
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

        var root = ViewQuery.From(await screen.Open());
        root.AssertContainsText("Ready");
        root.AssertContainsText("Opened PIN-Vault for Cloud / BYOK setup.");
    }
}
