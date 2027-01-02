using System.Collections.Concurrent;
using IntoChat.Sdk.Secrets;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Theme;
using IntoChat.Software.Settings.Contracts;
using IntoChat.Software.Settings.Internal;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;
using Xunit;

namespace IntoChat.Software.Settings.Specs;

public sealed class SecureVaultWindowFacts
{
    private const string MarkerKey = "sk-marker-7f3c19aa-never-log-me-5512";

    [Fact]
    public async Task SecureVault_Save_Without_A_Vault_Is_An_Error()
    {
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            ct: TestContext.Current.CancellationToken);

        var prompt = host.Brain.Get<ISecureVaultWindowScreen>("default");
        await prompt.Dispatch(ScreenCommands.Sends(new CommitVaultPromptSecretSignal("OPENAI_API_KEY", MarkerKey)));

        var json = await ReadViewAsync(prompt);
        Assert.Contains("The vault is not available. The key was not saved.", json, StringComparison.Ordinal);
        Assert.Contains($"\"statusKind\":{(int)StatusKind.Error}", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Saved OPENAI_API_KEY", json, StringComparison.Ordinal);

        // Nothing else may believe that a key exists.
        var settings = host.Brain.Get<ISettingsScreen>("default");
        await settings.Dispatch(ScreenCommands.Sends(new SelectSettingsPane("vault")));
        var settingsView = await settings.Open();
        Assert.NotNull(settingsView);
        Assert.DoesNotContain("OPENAI_API_KEY", settingsView.View.GetRawText(), StringComparison.Ordinal);
        var onboarding = host.Brain.Get<IOnboardingScreen>("default");
        await onboarding.Dispatch(ScreenCommands.Sends(new Internal.Panes.OnboardingGoStep(2)));
        var onboardingView = await onboarding.Open();
        Assert.NotNull(onboardingView);
        Assert.DoesNotContain("openai", onboardingView.View.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task SecureVault_Cancel_Forgets_The_Key_And_Reports_Nothing()
    {
        var vault = new FakeVaultPort();
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services => services.AddSingleton<ISecretVaultPort>(vault),
            ct: TestContext.Current.CancellationToken);

        var prompt = host.Brain.Get<ISecureVaultWindowScreen>("default");
        await prompt.Dispatch(ScreenCommands.Sends(new SetVaultPromptNameSignal("OPENAI_API_KEY")));
        await prompt.Dispatch(ScreenCommands.Sends(new StageVaultPromptSecretSignal(MarkerKey)));
        await prompt.Dispatch(ScreenCommands.Sends(new CancelVaultPromptSignal()));

        var json = await ReadViewAsync(prompt);
        Assert.DoesNotContain("Cancelled", json, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("statusKind", json, StringComparison.Ordinal);

        await prompt.Dispatch(ScreenCommands.Sends(new CommitVaultPromptSecretSignal()));
        Assert.False(vault.Contains("OPENAI_API_KEY"), "Save after Cancel must not find the key that was typed before.");
    }

    [Fact]
    public async Task SecureVault_Banner_Says_One_Thing()
    {
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            ct: TestContext.Current.CancellationToken);

        using var view = JsonDocument.Parse(await ReadViewAsync(host.Brain.Get<ISecureVaultWindowScreen>("default")));
        var banner = Assert.Single(Nodes(view.RootElement), static n => n.TryGetProperty("message", out _));
        Assert.Equal("The assistant never sees what you type.", banner.GetProperty("message").GetString());
        Assert.False(banner.TryGetProperty("title", out var title) && title.ValueKind == JsonValueKind.String);
    }

    [Fact]
    public async Task SecureVault_A_Typed_Key_Reaches_No_Log()
    {
        var vault = new FakeVaultPort();
        using var logs = new CapturingLoggerProvider();
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services =>
            {
                services.AddSingleton<ISecretVaultPort>(vault);
                services.AddLogging(logging => logging.SetMinimumLevel(LogLevel.Trace).AddProvider(logs));
                services.PostConfigure<LoggerFilterOptions>(static o =>
                {
                    o.MinLevel = LogLevel.Trace;
                    o.Rules.Clear();
                });
            },
            ct: TestContext.Current.CancellationToken);

        var prompt = host.Brain.Get<ISecureVaultWindowScreen>("default");
        await prompt.Dispatch(ScreenCommands.Sends(new SetVaultPromptNameSignal("OPENAI_API_KEY")));
        await prompt.Dispatch(ScreenCommands.Sends(new StageVaultPromptSecretSignal(MarkerKey)));
        await prompt.Dispatch(ScreenCommands.Sends(new CommitVaultPromptSecretSignal()));
        await prompt.Dispatch(ScreenCommands.Sends(new CommitVaultPromptSecretSignal("ANTHROPIC_API_KEY", MarkerKey)));

        Assert.True(vault.Contains("OPENAI_API_KEY"));
        Assert.True(vault.Contains("ANTHROPIC_API_KEY"));
        // The capture is real: it holds the lines of the calls that carried the key.
        Assert.Contains(logs.Lines, static line => line.Contains("app.vault-prompt/", StringComparison.Ordinal)
            && line.Contains("IScreen.Dispatch", StringComparison.Ordinal));
        Assert.DoesNotContain(logs.Lines, static line => line.Contains(MarkerKey, StringComparison.Ordinal));
    }

    private static async Task<string> ReadViewAsync(ISecureVaultWindowScreen screen)
    {
        var view = await screen.Open();
        Assert.NotNull(view);
        return view.View.GetRawText();
    }

    private static IEnumerable<JsonElement> Nodes(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.Object => element.EnumerateObject().SelectMany(static p => Nodes(p.Value)).Prepend(element),
        JsonValueKind.Array => element.EnumerateArray().SelectMany(static e => Nodes(e)),
        _ => [],
    };

    private sealed class CapturingLoggerProvider : ILoggerProvider, ILogger
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public ILogger CreateLogger(string categoryName) => this;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
            => Lines.Enqueue($"{formatter(state, exception)} {exception}");

        public void Dispose()
        {
        }
    }
}
