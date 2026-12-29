using IntoChat.Sdk.UI.Screens;
using IntoChat.Software.Settings.Contracts;
using IntoChat.Software.Settings.Internal.Panes;
using IntoChat.Testing;
using Xunit;

namespace IntoChat.Software.Settings.Specs;

public sealed class OnboardingScreenFacts
{
    [Fact]
    public async Task OnboardingScreen_Renders_Honest_Choices_With_Zero_Fake_Defaults()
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
        Assert.Contains("Start Private Local AI", json, StringComparison.Ordinal);
        Assert.Contains("Connect Cloud / BYOK", json, StringComparison.Ordinal);
        Assert.Contains("select:onboarding-model", json, StringComparison.Ordinal);
        Assert.Contains("Setup Needed", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Instant Bridge", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task OnboardingScreen_StartLocalOnboarding_Transitions_To_Completed()
    {
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>("default");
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
        await screen.Dispatch(ScreenCommands.Sends(new OpenCloudOnboarding()));

        var view = await screen.Open();
        Assert.NotNull(view);
        var json = view.View.GetRawText();

        Assert.Contains("Ready", json, StringComparison.Ordinal);
        Assert.Contains("Opened PIN-Vault for Cloud / BYOK setup.", json, StringComparison.Ordinal);
    }
}
