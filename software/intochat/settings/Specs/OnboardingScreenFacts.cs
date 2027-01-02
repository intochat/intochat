using DigitalBrain;
using IntoChat.Access;
using IntoChat.Neurons;
using IntoChat.Sdk.AI;
using IntoChat.Sdk.AI.Manifests;
using IntoChat.Sdk.Identity;
using IntoChat.Sdk.Identity.Access;
using IntoChat.Sdk.Sandbox.Apps;
using IntoChat.Sdk.Secrets;
using IntoChat.Sdk.Settings;
using IntoChat.Sdk.Storage.Confinement;
using IntoChat.Sdk.UI.Screens;
using IntoChat.Sdk.UI.Signals;
using IntoChat.Software.Settings.Contracts;
using IntoChat.Software.Settings.Internal;
using IntoChat.Software.Settings.Internal.Panes;
using IntoChat.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Orleans;
using Orleans.Storage;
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
        Assert.Contains("\"totalSteps\":3", json, StringComparison.Ordinal);
        Assert.Contains("Step 1 of 3", json, StringComparison.Ordinal);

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
        Assert.Contains("\"intentKind\":\"OpenWindow\"", json, StringComparison.Ordinal);
        Assert.Contains("\"arg\":\"vault-prompt\"", json, StringComparison.Ordinal);
        Assert.Contains("select:onboarding-model", json, StringComparison.Ordinal);
        Assert.Contains("Setup Needed", json, StringComparison.Ordinal);
        Assert.DoesNotContain("orbitalNodes", json, StringComparison.Ordinal);
        Assert.DoesNotContain("READY", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Instant Bridge", json, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData(4)]
    [InlineData(5)]
    public async Task OnboardingScreen_A_Saved_Removed_Step_Loads_As_Step_3(int savedStep)
    {
        var broker = new FakeFolderBroker { Scope = LocalAccessScope.SelectedFolders, Roots = ["/people/ann/Work"] };
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services =>
            {
                RegisterFakeAiProxies(services, new FakeModelProvisioner(), new FakeModelRegistry());
                services.AddSingleton<ILocalFolderLeaseBroker>(broker);
            },
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>("default");
        await host.Services.GetRequiredKeyedService<IGrainStorage>("brain-state").WriteStateAsync(
            "onboarding",
            screen.GetGrainId(),
            new GrainState<OnboardingState>(new OnboardingState { CurrentStep = savedStep, CompanionName = "Saved name" }));

        var json = await ReadViewAsync(screen);

        Assert.Contains("Step 3 of 3", json, StringComparison.Ordinal);
        Assert.Contains("Start Chatting with Saved name", json, StringComparison.Ordinal);
        // A step that loads as the Files step shows the real setting, as if the person had walked there.
        Assert.Contains("/people/ann/Work", json, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnboardingScreen_Has_No_Step_After_The_Files_Step()
    {
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services => services.AddSingleton<ILocalFolderLeaseBroker>(new FakeFolderBroker()),
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(5)));
        var json = await ReadViewAsync(screen);

        Assert.Contains("\"currentStep\":3", json, StringComparison.Ordinal);
        Assert.Contains("btn:onboarding-finish", json, StringComparison.Ordinal);
        Assert.Contains("btn:onboarding-back", json, StringComparison.Ordinal);
    }

    [Fact]
    public void OnboardingState_Never_Reuses_The_Retired_Serializer_Ids()
    {
        uint[] retired = [11, 12, 13, 14];
        var used = typeof(OnboardingState).GetProperties()
            .SelectMany(static p => p.GetCustomAttributes(typeof(IdAttribute), inherit: false).Cast<IdAttribute>())
            .Select(static a => a.Id)
            .ToArray();

        Assert.Contains(15u, used);
        Assert.Empty(used.Intersect(retired));
    }

    [Fact]
    public async Task OnboardingScreen_Files_Step_Shows_The_Real_Setting_And_Folders()
    {
        var broker = new FakeFolderBroker { Scope = LocalAccessScope.FullLocal, Roots = ["/"] };
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services => services.AddSingleton<ILocalFolderLeaseBroker>(broker),
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(3)));
        var full = await ReadViewAsync(screen);
        Assert.Contains("All my files", full, StringComparison.Ordinal);
        Assert.Contains("Only folders I allow", full, StringComparison.Ordinal);
        Assert.Equal("btn:access-full-local", SelectedAccessButton(full));
        Assert.Contains("A new list holds your Downloads folder.", full, StringComparison.Ordinal);

        // The setting changed somewhere else: the step shows it the next time it is opened.
        broker.Scope = LocalAccessScope.SelectedFolders;
        broker.Roots = ["/people/ann/Work", "/people/ann/Photos"];
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(2)));
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(3)));
        var selected = await ReadViewAsync(screen);
        Assert.Equal("btn:access-selected-folders", SelectedAccessButton(selected));
        Assert.Contains("/people/ann/Work, /people/ann/Photos", selected, StringComparison.Ordinal);
        Assert.DoesNotContain("\"intentKind\":\"OpenWindow\"", selected, StringComparison.Ordinal); // no app has a control to add a folder

        broker.Roots = [];
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(3)));
        Assert.Contains("No folder is allowed yet.", await ReadViewAsync(screen), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnboardingScreen_A_Failed_File_Access_Save_Is_Shown_And_The_Old_Setting_Stays()
    {
        var broker = new FakeFolderBroker { SetException = new InvalidOperationException("The disk is full.") };
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services => services.AddSingleton<ILocalFolderLeaseBroker>(broker),
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(3)));
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingSetFileAccessScope("selected-folders")));
        var failed = await ReadViewAsync(screen);
        Assert.Contains("banner:onboarding-error", failed, StringComparison.Ordinal);
        Assert.Contains("The disk is full.", failed, StringComparison.Ordinal);
        Assert.Equal("btn:access-full-local", SelectedAccessButton(failed));

        broker.SetException = null;
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingSetFileAccessScope("selected-folders")));
        var saved = await ReadViewAsync(screen);
        Assert.DoesNotContain("banner:onboarding-error", saved, StringComparison.Ordinal);
        Assert.Equal("btn:access-selected-folders", SelectedAccessButton(saved));
        Assert.Equal(LocalAccessScope.SelectedFolders, broker.Scope);
        Assert.Null(AccessButtonLabelled(saved, "Try again"));
    }

    [Fact]
    public async Task OnboardingScreen_Finish_Saves_A_File_Access_Choice_That_Failed_Before_And_Stays_Open_Until_It_Is_Saved()
    {
        var broker = new FakeFolderBroker { SetException = new InvalidOperationException("The disk is full.") };
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services =>
            {
                RegisterFakeAiProxies(services, new FakeModelProvisioner(), new FakeModelRegistry());
                services.AddSingleton<ILocalFolderLeaseBroker>(broker);
            },
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(3)));
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingSetFileAccessScope("selected-folders")));

        // Leaving the step removes the message, but the choice that was not saved stays visible.
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(2)));
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(3)));
        var unsaved = await ReadViewAsync(screen);
        Assert.DoesNotContain("banner:onboarding-error", unsaved, StringComparison.Ordinal);
        Assert.Equal("btn:access-full-local", SelectedAccessButton(unsaved));
        Assert.Equal("btn:access-selected-folders", AccessButtonLabelled(unsaved, "Try again"));
        Assert.Contains("This choice is not saved.", unsaved, StringComparison.Ordinal);

        await screen.Dispatch(ScreenCommands.Sends(new OnboardingFinish()));
        Assert.Contains("Could not save the file access setting. The disk is full.", await ReadViewAsync(screen), StringComparison.Ordinal);
        Assert.False(await IsOnboardingCompletedAsync(host));
        Assert.DoesNotContain(host.EmittedSignals<WindowOpenRequested>(), static s => s.AppId == "onboarding:complete");

        broker.SetException = null;
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingFinish()));
        Assert.Equal(LocalAccessScope.SelectedFolders, broker.Scope);
        Assert.True(await IsOnboardingCompletedAsync(host));
        Assert.DoesNotContain("banner:onboarding-error", await ReadViewAsync(screen), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnboardingScreen_A_Later_File_Access_Choice_Replaces_One_That_Was_Not_Saved()
    {
        var broker = new FakeFolderBroker { SetException = new InvalidOperationException("The disk is full.") };
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services =>
            {
                RegisterFakeAiProxies(services, new FakeModelProvisioner(), new FakeModelRegistry());
                services.AddSingleton<ILocalFolderLeaseBroker>(broker);
            },
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(3)));
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingSetFileAccessScope("selected-folders")));

        // The choice was made somewhere else in the meantime, so nothing is left to save.
        broker.Scope = LocalAccessScope.SelectedFolders;
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(3)));
        var settled = await ReadViewAsync(screen);
        Assert.Equal("btn:access-selected-folders", SelectedAccessButton(settled));
        Assert.Null(AccessButtonLabelled(settled, "Try again"));

        broker.Scope = LocalAccessScope.FullLocal;
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingSetFileAccessScope("selected-folders")));
        broker.SetException = null;
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingSetFileAccessScope("full-local")));
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingFinish()));

        Assert.Equal(LocalAccessScope.FullLocal, broker.Scope);
        Assert.True(await IsOnboardingCompletedAsync(host));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task OnboardingScreen_An_Unreadable_File_Access_Setting_Is_Never_Shown_As_Chosen(bool brokerPresent)
    {
        var broker = new FakeFolderBroker { ReadException = new TimeoutException("No answer.") };
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services =>
            {
                if (brokerPresent) { services.AddSingleton<ILocalFolderLeaseBroker>(broker); }
            },
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(3)));
        var json = await ReadViewAsync(screen);
        Assert.Contains("banner:onboarding-error", json, StringComparison.Ordinal);
        Assert.Contains("btn:onboarding-reread-files", json, StringComparison.Ordinal);
        Assert.Null(SelectedAccessButton(json));

        if (brokerPresent)
        {
            broker.ReadException = null;
            await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(3)));
            var recovered = await ReadViewAsync(screen);
            Assert.DoesNotContain("banner:onboarding-error", recovered, StringComparison.Ordinal);
            Assert.Equal("btn:access-full-local", SelectedAccessButton(recovered));
        }
    }

    [Fact]
    public async Task OnboardingScreen_Finish_Saves_Names_Mascot_And_The_Flag_And_Keeps_The_Saved_Scope()
    {
        var broker = new FakeFolderBroker();
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services =>
            {
                RegisterFakeAiProxies(services, new FakeModelProvisioner(), new FakeModelRegistry());
                services.AddSingleton<ILocalFolderLeaseBroker>(broker);
            },
            ct: TestContext.Current.CancellationToken);

        var companion = host.Brain.Get<ICompanion>(new NeuronId(new BrainId("owner"), "os.companion", ICompanion.DefaultKey));
        _ = await companion.SetEnabled(false);

        var screen = host.Brain.Get<IOnboardingScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingStepMascot(1)));
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingSetCompanionName("Robin")));
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingSetOwnerName("Ann")));
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(3)));
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingSetFileAccessScope("selected-folders")));
        Assert.False(await IsOnboardingCompletedAsync(host));

        await screen.Dispatch(ScreenCommands.Sends(new OnboardingFinish()));

        var settings = await ReadSettingsAsync(host);
        Assert.True(settings.OnboardingCompleted);
        Assert.Equal("Ann", settings.DisplayName);
        Assert.Equal("Robin", settings.AssistantName);
        Assert.Equal(LocalAccessScope.SelectedFolders, broker.Scope);
        var config = await ReadCompanionAsync(host);
        Assert.Equal("sizzy", config.MascotId);
        Assert.False(config.Enabled, "Finish saves the mascot and leaves the floating window as the person set it.");
        Assert.Contains(host.EmittedSignals<WindowOpenRequested>(), static s => s.AppId == "onboarding:complete");
    }

    [Theory]
    [InlineData(typeof(IUserSettings), nameof(IUserSettings.Patch), "the names")]
    [InlineData(typeof(ICompanion), nameof(ICompanion.SelectMascot), "the mascot")]
    public async Task OnboardingScreen_A_Failed_Save_On_Finish_Is_Shown_And_Setup_Stays_Open(Type contract, string method, string expected)
    {
        var failure = new FailingCallFilter(contract, method);
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services =>
            {
                RegisterFakeAiProxies(services, new FakeModelProvisioner(), new FakeModelRegistry());
                services.AddSingleton<ILocalFolderLeaseBroker>(new FakeFolderBroker());
                services.AddSingleton<IIncomingGrainCallFilter>(failure);
            },
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(3)));
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingFinish()));

        var failed = await ReadViewAsync(screen);
        Assert.Contains("banner:onboarding-error", failed, StringComparison.Ordinal);
        Assert.Contains($"Could not save {expected}.", failed, StringComparison.Ordinal);
        Assert.Contains("The disk is full.", failed, StringComparison.Ordinal);
        Assert.False(await IsOnboardingCompletedAsync(host));
        Assert.DoesNotContain(host.EmittedSignals<WindowOpenRequested>(), static s => s.AppId == "onboarding:complete");

        failure.Armed = false;
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingFinish()));
        Assert.DoesNotContain("banner:onboarding-error", await ReadViewAsync(screen), StringComparison.Ordinal);
        Assert.True(await IsOnboardingCompletedAsync(host));
    }

    [Fact]
    public async Task OnboardingScreen_Skip_Completes_Setup_And_Saves_No_Names()
    {
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services => RegisterFakeAiProxies(services, new FakeModelProvisioner(), new FakeModelRegistry()),
            ct: TestContext.Current.CancellationToken);

        var before = await ReadSettingsAsync(host);
        Assert.False(before.OnboardingCompleted);

        var screen = host.Brain.Get<IOnboardingScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingSetOwnerName("Ann")));
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingSkip()));

        var after = await ReadSettingsAsync(host);
        Assert.True(after.OnboardingCompleted);
        Assert.Equal(before.DisplayName, after.DisplayName);
        Assert.Contains(host.EmittedSignals<WindowOpenRequested>(), static s => s.AppId == "onboarding:complete");
    }

    [Fact]
    public async Task OnboardingScreen_ConnectSpark_Saves_The_Address_Without_Completing_Setup()
    {
        var registry = new FakeModelRegistry();
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services => RegisterFakeAiProxies(services, new FakeModelProvisioner(), registry),
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(2)));
        await screen.Dispatch(ScreenCommands.Sends(new ConnectSparkOnboarding("http://cluster.test:8000/v1")));

        Assert.Equal("http://cluster.test:8000/v1", registry.LastEndpoint);
        Assert.DoesNotContain("Continue to Chat", await ReadViewAsync(screen), StringComparison.Ordinal);
        Assert.False(await IsOnboardingCompletedAsync(host));
    }

    [Fact]
    public async Task OnboardingScreen_A_Failed_Cluster_Connection_Is_Retried_With_The_Same_Address()
    {
        var provisioner = new FakeModelProvisioner();
        var registry = new FakeModelRegistry { EndpointException = new InvalidOperationException("The disk is full.") };
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services => RegisterFakeAiProxies(services, provisioner, registry),
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(2)));
        await screen.Dispatch(ScreenCommands.Sends(new ConnectSparkOnboarding("http://cluster.test:8000/v1")));
        Assert.Contains("\"btn:onboarding-retry\"", await ReadViewAsync(screen), StringComparison.Ordinal);

        registry.EndpointException = null;
        await screen.Dispatch(ScreenCommands.Sends(new RetryOnboardingSetup()));
        Assert.Equal("http://cluster.test:8000/v1", registry.LastEndpoint);
        Assert.Null(provisioner.LastInstalledModelId);
        Assert.DoesNotContain("banner:onboarding-error", await ReadViewAsync(screen), StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnboardingScreen_A_Failed_Skip_Offers_No_Retry_That_Starts_A_Download()
    {
        var provisioner = new FakeModelProvisioner { InstallException = new InvalidOperationException("No network.") };
        var failure = new FailingCallFilter(typeof(IUserSettings), nameof(IUserSettings.SetOnboardingCompleted));
        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services =>
            {
                RegisterFakeAiProxies(services, provisioner, new FakeModelRegistry());
                services.AddSingleton<IIncomingGrainCallFilter>(failure);
            },
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(2)));
        await screen.Dispatch(ScreenCommands.Sends(new StartLocalOnboarding("qwen3:8b")));
        provisioner.InstallException = null;
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingSkip()));

        var failed = await ReadViewAsync(screen);
        Assert.Contains("Could not skip setup.", failed, StringComparison.Ordinal);
        Assert.DoesNotContain("\"btn:onboarding-retry\"", failed, StringComparison.Ordinal);
        Assert.False(await IsOnboardingCompletedAsync(host));

        await screen.Dispatch(ScreenCommands.Sends(new RetryOnboardingSetup()));
        Assert.Null(provisioner.LastInstalledModelId);

        failure.Armed = false;
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingSkip()));
        Assert.True(await IsOnboardingCompletedAsync(host));
    }

    private static string? SelectedAccessButton(string viewJson) => AccessButtonLabelled(viewJson, "Selected");

    private static string? AccessButtonLabelled(string viewJson, string wanted)
    {
        using var view = JsonDocument.Parse(viewJson);
        return Find(view.RootElement);

        string? Find(JsonElement element)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    if (element.TryGetProperty("key", out var key)
                        && key.ValueKind == JsonValueKind.String
                        && key.GetString() is { } name
                        && name.StartsWith("btn:access-", StringComparison.Ordinal)
                        && element.TryGetProperty("label", out var label)
                        && label.GetString() == wanted)
                    {
                        return name;
                    }

                    return element.EnumerateObject().Select(p => Find(p.Value)).FirstOrDefault(static r => r is not null);
                case JsonValueKind.Array:
                    return element.EnumerateArray().Select(Find).FirstOrDefault(static r => r is not null);
                default:
                    return null;
            }
        }
    }

    [Fact]
    public async Task OnboardingScreen_StartLocalOnboarding_Installs_The_Model_Without_Completing_Setup()
    {
        var provisioner = new FakeModelProvisioner();
        var registry = new FakeModelRegistry();

        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services => RegisterFakeAiProxies(services, provisioner, registry),
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(2)));
        await screen.Dispatch(ScreenCommands.Sends(new SelectOnboardingModel("qwen3:8b")));
        await screen.Dispatch(ScreenCommands.Sends(new StartLocalOnboarding("qwen3:8b")));

        var view = await screen.Open();
        Assert.NotNull(view);
        var json = view.View.GetRawText();

        Assert.Contains("(qwen3:8b).", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"label\":\"Ready\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Setup Needed", json, StringComparison.Ordinal);
        Assert.DoesNotContain("Continue to Chat", json, StringComparison.Ordinal);
        Assert.DoesNotContain("\"intentKind\":\"CloseWindow\"", json, StringComparison.Ordinal);
        Assert.DoesNotContain("progress:onboarding-setup", json, StringComparison.Ordinal);
        Assert.Equal("qwen3:8b", provisioner.LastInstalledModelId);
        Assert.False(await IsOnboardingCompletedAsync(host));
    }

    [Fact]
    public async Task OnboardingScreen_StartLocalOnboarding_Failure_Shows_Fault_Banner_And_Retries_Cleanly()
    {
        var provisioner = new FakeModelProvisioner
        {
            InstallException = new InvalidOperationException("Network timeout while downloading weights."),
        };
        var registry = new FakeModelRegistry();

        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services => RegisterFakeAiProxies(services, provisioner, registry),
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(2)));
        await screen.Dispatch(ScreenCommands.Sends(new StartLocalOnboarding("qwen3:8b")));

        var failedView = await screen.Open();
        Assert.NotNull(failedView);
        var failedJson = failedView.View.GetRawText();

        Assert.Contains("banner:onboarding-error", failedJson, StringComparison.Ordinal);
        Assert.Contains("Network timeout while downloading weights.", failedJson, StringComparison.Ordinal);
        Assert.Contains("btn:onboarding-retry", failedJson, StringComparison.Ordinal);
        Assert.Contains("Retry", failedJson, StringComparison.Ordinal);
        Assert.DoesNotContain("Continue to Chat", failedJson, StringComparison.Ordinal);
        Assert.DoesNotContain("\"label\":\"Ready\"", failedJson, StringComparison.Ordinal);
        Assert.DoesNotContain("progress:onboarding-setup", failedJson, StringComparison.Ordinal);
        Assert.False(await IsOnboardingCompletedAsync(host));

        // Recover on retry
        provisioner.InstallException = null;
        await screen.Dispatch(ScreenCommands.Sends(new RetryOnboardingSetup()));

        var recoveredView = await screen.Open();
        Assert.NotNull(recoveredView);
        var recoveredJson = recoveredView.View.GetRawText();

        Assert.DoesNotContain("banner:onboarding-error", recoveredJson, StringComparison.Ordinal);
        Assert.DoesNotContain("Continue to Chat", recoveredJson, StringComparison.Ordinal);
        Assert.Equal("qwen3:8b", provisioner.LastInstalledModelId);
        Assert.False(await IsOnboardingCompletedAsync(host));
    }

    [Fact]
    public async Task OnboardingScreen_UseDetectedLocalModel_Success_And_Failure_Paths()
    {
        var provisioner = new FakeModelProvisioner();
        var registry = new FakeModelRegistry
        {
            BindException = new InvalidOperationException("Ollama daemon unavailable."),
        };

        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services => RegisterFakeAiProxies(services, provisioner, registry),
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(2)));
        await screen.Dispatch(ScreenCommands.Sends(new UseDetectedLocalModel("ollama/qwen3:8b")));

        var failedView = await screen.Open();
        Assert.NotNull(failedView);
        var failedJson = failedView.View.GetRawText();
        Assert.Contains("banner:onboarding-error", failedJson, StringComparison.Ordinal);
        Assert.Contains("Ollama daemon unavailable.", failedJson, StringComparison.Ordinal);
        Assert.DoesNotContain("Continue to Chat", failedJson, StringComparison.Ordinal);
        Assert.False(await IsOnboardingCompletedAsync(host));

        registry.BindException = null;
        await screen.Dispatch(ScreenCommands.Sends(new RetryOnboardingSetup()));

        var okView = await screen.Open();
        Assert.NotNull(okView);
        var okJson = okView.View.GetRawText();
        Assert.Contains("Using existing local model (ollama/qwen3:8b).", okJson, StringComparison.Ordinal);
        Assert.DoesNotContain("Continue to Chat", okJson, StringComparison.Ordinal);
        Assert.Equal("ollama/qwen3:8b", registry.LastBoundModelId);
        Assert.False(await IsOnboardingCompletedAsync(host));
    }

    [Fact]
    public async Task OnboardingScreen_HardwareProbeFailure_Shows_Fallback_And_Retry_Button()
    {
        var provisioner = new FakeModelProvisioner
        {
            ProbeException = new InvalidOperationException("GPU probe failed"),
        };
        var registry = new FakeModelRegistry();

        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services => RegisterFakeAiProxies(services, provisioner, registry),
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>("default");
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(2)));

        var view = await screen.Open();
        Assert.NotNull(view);
        var json = view.View.GetRawText();

        Assert.Contains(OnboardingScreen.HardwareProbeFallbackSummary, json, StringComparison.Ordinal);
        Assert.DoesNotContain("Probing hardware…", json, StringComparison.Ordinal);
        Assert.Contains("btn:onboarding-retry-hardware", json, StringComparison.Ordinal);

        provisioner.ProbeException = null;
        await screen.Dispatch(ScreenCommands.Sends(new RetryHardwareProbe()));

        var retried = await screen.Open();
        Assert.NotNull(retried);
        var retriedJson = retried.View.GetRawText();
        Assert.Contains("16 GB RAM", retriedJson, StringComparison.Ordinal);
        Assert.DoesNotContain("btn:onboarding-retry-hardware", retriedJson, StringComparison.Ordinal);
    }

    [Fact]
    public async Task OnboardingScreen_A_Saved_Cloud_Key_Updates_Step2_Without_Completing_Setup()
    {
        var provisioner = new FakeModelProvisioner();
        var registry = new FakeModelRegistry();
        var vault = new FakeVaultPort();

        await using var host = await SoftwareTestHarness<SettingsPackage>.StartAsync(
            mode: SoftwareRuntimeMode.OrleansTestCluster,
            defaultBrain: "owner",
            configureFakes: services =>
            {
                RegisterFakeAiProxies(services, provisioner, registry);
                services.AddSingleton<ISecretVaultPort>(vault);
            },
            ct: TestContext.Current.CancellationToken);

        var screen = host.Brain.Get<IOnboardingScreen>(new NeuronId(new BrainId("owner"), "app.onboarding", "default"));
        await screen.Dispatch(ScreenCommands.Sends(new OnboardingGoStep(2)));
        await screen.Dispatch(ScreenCommands.Sends(new OpenCloudOnboarding()));

        var waitingView = await screen.Open();
        Assert.NotNull(waitingView);
        var waitingJson = waitingView.View.GetRawText();
        Assert.DoesNotContain("\"label\":\"Ready\"", waitingJson, StringComparison.Ordinal);
        Assert.DoesNotContain("Continue to Chat", waitingJson, StringComparison.Ordinal);
        Assert.False(await IsOnboardingCompletedAsync(host));

        const string secretPlaintext = "sk-live-super-secret-value-9999";
        var vaultScreen = host.Brain.Get<ISecureVaultWindowScreen>("default");
        await vaultScreen.Dispatch(ScreenCommands.Sends(new CommitVaultPromptSecretSignal("OPENAI_API_KEY", secretPlaintext)));
        var vaultView = await vaultScreen.Open();
        Assert.NotNull(vaultView);
        var vaultJson = vaultView.View.GetRawText();
        Assert.Contains("Saved OPENAI_API_KEY", vaultJson, StringComparison.Ordinal);
        Assert.DoesNotContain(secretPlaintext, vaultJson, StringComparison.Ordinal);

        var readyView = await screen.Open();
        Assert.NotNull(readyView);
        var readyJson = readyView.View.GetRawText();

        Assert.Contains("Saved the key for openai.", readyJson, StringComparison.Ordinal);
        Assert.DoesNotContain("Continue to Chat", readyJson, StringComparison.Ordinal);
        Assert.DoesNotContain(secretPlaintext, readyJson, StringComparison.Ordinal);
        Assert.False(await IsOnboardingCompletedAsync(host));
    }

    private static async Task<bool> IsOnboardingCompletedAsync(SoftwareTestHarness<SettingsPackage> host)
    {
        var settings = await ReadSettingsAsync(host);
        return settings.OnboardingCompleted;
    }

    private static async Task<string> ReadViewAsync(IOnboardingScreen screen)
    {
        var view = await screen.Open();
        Assert.NotNull(view);
        return view.View.GetRawText();
    }

    private static Task<UserSettingsState> ReadSettingsAsync(SoftwareTestHarness<SettingsPackage> host)
        => host.Brain.Get<IUserSettings>(new NeuronId(new BrainId("owner"), "os.settings", IUserSettings.DefaultKey)).Read();

    private static Task<CompanionConfig> ReadCompanionAsync(SoftwareTestHarness<SettingsPackage> host)
        => host.Brain.Get<ICompanion>(new NeuronId(new BrainId("owner"), "os.companion", ICompanion.DefaultKey)).Read();

    private static void RegisterFakeAiProxies(
        IServiceCollection services,
        FakeModelProvisioner provisioner,
        FakeModelRegistry registry)
    {
        services.AddSingleton<IIncomingGrainCallFilter>(new TestOwnerCallerFilter("owner"));
        var existing = services.LastOrDefault(static d => d.ServiceType == typeof(INeuronProxies));
        services.RemoveAll<INeuronProxies>();
        services.AddSingleton<INeuronProxies>(sp =>
        {
            INeuronProxies? inner = existing?.ImplementationInstance as INeuronProxies
                ?? (existing?.ImplementationFactory?.Invoke(sp) as INeuronProxies)
                ?? (existing?.ImplementationType is { } t ? ActivatorUtilities.CreateInstance(sp, t) as INeuronProxies : null);
            return new FakeAiNeuronProxies(inner, provisioner, registry);
        });
    }

    private sealed class TestOwnerCallerFilter(string brainId) : IIncomingGrainCallFilter
    {
        public async Task Invoke(IIncomingGrainCallContext context)
        {
            using var _ = OrleansCallerAmbient.Instance.Enter(Caller.OfPerson(new BrainId(brainId), brainId));
            await context.Invoke();
        }
    }

    private sealed class FailingCallFilter(Type contract, string method) : IIncomingGrainCallFilter
    {
        public bool Armed { get; set; } = true;

        public Task Invoke(IIncomingGrainCallContext context)
            => Armed && context.InterfaceMethod.DeclaringType == contract && context.InterfaceMethod.Name == method
                ? throw new InvalidOperationException("The disk is full.")
                : context.Invoke();
    }

    private sealed class FakeFolderBroker : ILocalFolderLeaseBroker
    {
        public LocalAccessScope Scope { get; set; } = LocalAccessScope.FullLocal;
        public string[] Roots { get; set; } = [];
        public Exception? ReadException { get; set; }
        public Exception? SetException { get; set; }

        public Task<LocalAccessScope> GetScopeAsync(BrainId brain, CancellationToken ct = default)
            => ReadException is null ? Task.FromResult(Scope) : Task.FromException<LocalAccessScope>(ReadException);

        public Task SetScopeAsync(BrainId brain, LocalAccessScope scope, CancellationToken ct = default)
        {
            if (SetException is not null) { return Task.FromException(SetException); }
            Scope = scope;
            return Task.CompletedTask;
        }

        public Task<string[]> ListRootsAsync(BrainId brain, CancellationToken ct = default)
            => ReadException is null ? Task.FromResult(Roots) : Task.FromException<string[]>(ReadException);

        public Task AllowRootAsync(BrainId brain, string folderPath, CancellationToken ct = default) => throw new NotSupportedException();
        public Task RevokeRootAsync(BrainId brain, string folderPath, CancellationToken ct = default) => throw new NotSupportedException();
        public Task GrantSessionLeaseAsync(BrainId brain, string conversationId, string path, bool readOnly = false, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string> AuthorizePathAsync(BrainId brain, string? conversationId, string path, bool writeAccess, CancellationToken ct = default) => throw new NotSupportedException();
    }

    private sealed class FakeAiNeuronProxies(
        INeuronProxies? inner,
        IModelProvisioner provisioner,
        IModelRegistry registry) : INeuronProxies
    {
        public T Get<T>(NeuronId id) where T : class
        {
            if (typeof(T) == typeof(IModelProvisioner))
            {
                return (T)(object)provisioner;
            }

            if (typeof(T) == typeof(IModelRegistry))
            {
                return (T)(object)registry;
            }

            return inner is not null
                ? inner.Get<T>(id)
                : throw new InvalidOperationException($"No proxy registered for {typeof(T).FullName}.");
        }
    }

    private abstract class FakeNeuronBase : INeuron
    {
        public Task Fire(Impulse<Signal> impulse) => Task.CompletedTask;
        public IAsyncEnumerable<Impulse<Signal>> Propagate(Impulse<Signal> impulse, CancellationToken ct = default) => AsyncEnumerable.Empty<Impulse<Signal>>();
        public Task Connect(SynapseEdge edge, CancellationToken ct = default) => Task.CompletedTask;
        public Task Disconnect(SynapseId id, CancellationToken ct = default) => Task.CompletedTask;
        public ValueTask<SynapseEdge[]> Synapses() => ValueTask.FromResult(Array.Empty<SynapseEdge>());
        public Task Reinforce(CauseId cause, Outcome outcome, CancellationToken ct = default) => Task.CompletedTask;
    }

    private sealed class FakeModelProvisioner : FakeNeuronBase, IModelProvisioner
    {
        public Exception? ProbeException { get; set; }
        public Exception? InstallException { get; set; }
        public string? LastInstalledModelId { get; private set; }

        public Task<HardwareCapabilityProfile> ProbeHardwareAsync(CancellationToken ct = default)
        {
            if (ProbeException is not null)
            {
                throw ProbeException;
            }

            return Task.FromResult(new HardwareCapabilityProfile(
                RamBytes: 16L * 1024 * 1024 * 1024,
                VramBytes: 8L * 1024 * 1024 * 1024,
                FreeDiskBytes: 100L * 1024 * 1024 * 1024,
                Accelerators: [Accelerator.Metal],
                RecommendedTier: 2));
        }

        public Task<DownloadJob> EnsureInstalledAsync(ModelId modelId, bool promoteRoleWhenReady = false, CancellationToken ct = default)
        {
            if (InstallException is not null)
            {
                throw InstallException;
            }

            LastInstalledModelId = modelId.Value;
            return Task.FromResult(new DownloadJob(modelId, DownloadState.Ready, 1024, 1024, promoteRoleWhenReady));
        }

        public Task PauseAsync(ModelId modelId, CancellationToken ct = default) => Task.CompletedTask;
        public Task ResumeAsync(ModelId modelId, CancellationToken ct = default) => Task.CompletedTask;
        public Task UninstallAsync(ModelId modelId, CancellationToken ct = default) => Task.CompletedTask;
        public Task<DownloadJob> ImportOfflinePackAsync(string packFilePath, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<string> ExportOfflinePackAsync(ModelId modelId, string destinationPackPath, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<TransferSnapshot[]> ListTransfersAsync(CancellationToken ct = default) => Task.FromResult(Array.Empty<TransferSnapshot>());
        public Task<int> ReconcileTransfersAsync(CancellationToken ct = default) => Task.FromResult(0);
        public Task SubscribeProgressAsync(ITransferProgressObserver observer) => Task.CompletedTask;
        public Task UnsubscribeProgressAsync(ITransferProgressObserver observer) => Task.CompletedTask;
        public Task NotifyProgressAsync(TransferProgressTick tick) => Task.CompletedTask;
    }

    private sealed class FakeModelRegistry : FakeNeuronBase, IModelRegistry
    {
        public Exception? BindException { get; set; }
        public string? LastBoundModelId { get; private set; }
        public Exception? EndpointException { get; set; }
        public string? LastEndpoint { get; private set; }

        public Task<ModelRegistrySnapshot> ReadAsync(CancellationToken ct = default)
            => Task.FromResult(new ModelRegistrySnapshot([], RoutingProfile.Balanced, [], DateTimeOffset.UnixEpoch));

        public Task<ModelManifest[]> ListManifestsAsync(CancellationToken ct = default)
            => Task.FromResult(Array.Empty<ModelManifest>());

        public Task RegisterManifestAsync(ModelManifest manifest, CancellationToken ct = default) => Task.CompletedTask;

        public Task<ResolvedRoute> ResolveAsync(ModelRole role, ModelAbilities required, int minContextTokens = 16384, CancellationToken ct = default)
            => throw new NotSupportedException();

        public Task<ProviderRouterSnapshotDto> BindRoleAsync(ModelRole role, ModelId? modelId, CancellationToken ct = default)
        {
            if (BindException is not null)
            {
                throw BindException;
            }

            LastBoundModelId = modelId?.Value;
            return Task.FromResult(new ProviderRouterSnapshotDto(modelId?.Value ?? string.Empty, []));
        }

        public Task<ProviderRouterSnapshotDto> SetProfileAsync(RoutingProfile profile, CancellationToken ct = default)
            => Task.FromResult(new ProviderRouterSnapshotDto(string.Empty, []));

        public Task<ProviderRouterSnapshotDto> ReadRouterAsync(CancellationToken ct = default)
            => Task.FromResult(new ProviderRouterSnapshotDto(string.Empty, []));

        public Task<ProviderRouterSnapshotDto> SelectRouterModelAsync(string modelId, CancellationToken ct = default)
            => Task.FromResult(new ProviderRouterSnapshotDto(modelId, []));

        public Task<ProviderProbeResultDto> ProbeAsync(string? providerId = null, CancellationToken ct = default)
            => Task.FromResult(new ProviderProbeResultDto(true, "ok"));

        public Task SetProviderConfiguredAsync(string providerId, bool configured, CancellationToken ct = default)
            => Task.CompletedTask;

        public Task<ProviderRouterSnapshotDto> SetIntoChatEndpointAsync(string? endpointUrl, CancellationToken ct = default)
        {
            if (EndpointException is not null)
            {
                throw EndpointException;
            }

            LastEndpoint = endpointUrl;
            return Task.FromResult(new ProviderRouterSnapshotDto(string.Empty, []) { IntoChatEndpoint = endpointUrl });
        }

        public Task<ProviderRouterSnapshotDto> SetOpenAiEndpointAsync(string? endpointUrl, CancellationToken ct = default)
            => Task.FromResult(new ProviderRouterSnapshotDto(string.Empty, []));
    }
}
