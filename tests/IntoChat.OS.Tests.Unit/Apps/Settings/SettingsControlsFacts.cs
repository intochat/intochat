using System.Text.Json;
using Microsoft.Extensions.Configuration;
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.Units;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Apps.Settings.Fields;
using IntoChat.OS.Modules.AI.Models;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Devices;
using IntoChat.OS.Modules.Devices.Link;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Apps.Tests.Unit.Settings;

// Settings' preferences are control neurons mounted inside each bounded-context sub-screen:
// commands route hop-by-hop through SettingsApp -> sub-screen -> control neuron.
public sealed class SettingsControlsFacts
{
    private static readonly BrainId Brain = new("local");

    private static async Task<InstalledApp<SettingsApp>> Settings(TestOS os, string section, string? subPage = null)
    {
        os.RegisterSettingsSubScreens();
        var settings = await os.Install<SettingsApp>();
        await settings.Request("navigate", new SettingsNavigate(section, subPage));
        return settings;
    }

    private static async Task Send(InstalledApp<SettingsApp> settings, string targetPath, Signal command)
        => await settings.SendChildCommandAsync(targetPath, command, Brain);

    // The same press as Send, by another caller (a member, a delegated caller).
    private static async Task SendAs(InstalledApp<SettingsApp> settings, DigitalBrain.Access.Caller caller, string targetPath, Signal command)
    {
        var normalizedPath = SettingsTestExtensions.NormalizeChildTargetPath(targetPath);
        var alias = command.GetType().GetCustomAttributes(typeof(SignalAttribute), false).Cast<SignalAttribute>().Single().Alias;
        using (settings.OS.Edge.Enter(caller))
        {
            await settings.Screen.Dispatch(new Command(normalizedPath, alias, JsonSerializer.SerializeToElement(command, command.GetType(), JsonSerializerOptions.Web)));
        }
        await settings.OS.Idle();
    }

    // A consent row's switch: the value the screen draws on it (a controlled switch), and the command its change is.
    private static JsonElement ConsentSwitch(JsonElement view, string key)
        => Slots(view).Single(node => node.GetProperty("neuronUri").GetString()!.EndsWith("/" + key, StringComparison.Ordinal)).GetProperty("props");

    private static bool ConsentIsOn(JsonElement view, string key) => ConsentSwitch(view, key).GetProperty("isOn").GetBoolean();

    // Settings' rejection banner (above the section) carries a refused consent change.
    private static bool ShowsConsentRefusal(InstalledApp<SettingsApp> settings)
        => settings.App.LastRejection is { } rejected && rejected.Messages.Contains(SettingsApp.ConsentRefused);

    // Who owns the install's home brain, as Settings reads it (IBrainOwners): this account, for every brain.
    private sealed class InstallOwner(string account) : IntoChat.OS.Modules.Apps.IBrainOwners
    {
        public static IntoChat.OS.Modules.Apps.IBrainOwners Is(string account) => new InstallOwner(account);

        public Task<string?> OwnerAccount(BrainId brain, CancellationToken cancellationToken = default) => Task.FromResult<string?>(account);
    }

    private static async Task<UserSettingsState> ReadUserSettingsAsync(TestOS os)
    {
        using var person = os.Edge.Enter(os.Edge.Person("local", "local", Brain));
        return await os.Get<IUserSettings>(new NeuronId(Brain, "os.settings", "settings")).Read();
    }

    private static IEnumerable<JsonElement> Slots(JsonElement json) => json.ValueKind switch
    {
        JsonValueKind.Object => (json.TryGetProperty("refKind", out var kind) && kind.GetString() == "child" ? [json] : Enumerable.Empty<JsonElement>())
            .Concat(json.EnumerateObject().SelectMany(property => Slots(property.Value))),
        JsonValueKind.Array => json.EnumerateArray().SelectMany(Slots),
        _ => [],
    };

    [Fact]
    public async Task TogglesCombosRegionalFriendFormsSearchManagedControlsAndLegacyStateLoadProperly()
    {
        var loadedLegacy = JsonSerializer.Deserialize<SettingsAppState>("""
            {"title":"Settings","status":"Settings","displayName":"Ada","theme":"dark","defaultModel":"qwen3.5:4b","section":"models",
             "availableModels":[{"id":"qwen3.5:4b","label":"Qwen 3.5 4B","available":true,"providerLabel":"Ollama (Local GPU)"}]}
            """, JsonSerializerOptions.Web);
        Assert.NotNull(loadedLegacy);
        Assert.Equal(("models", "Settings"), (loadedLegacy.Section, loadedLegacy.Title));

        await using var os = TestOS.Local().RegisterCatalog();
        var settings = await Settings(os, "desktop");

        await Send(settings, "general/bar-clock", new SetChecked(false));
        Assert.Contains((await ReadUserSettingsAsync(os)).Variables ?? [], v => v.Key == "settings.toggle.bar-clock" && v.Value == "false");
        await Send(settings, "general/bar-clock", new SetChecked(true));
        Assert.Contains((await ReadUserSettingsAsync(os)).Variables ?? [], v => v.Key == "settings.toggle.bar-clock" && v.Value == "true");

        await Send(settings, "general/bar-layout", new DigitalBrain.UI.Commands.Select("compact-pill"));
        Assert.Equal("compact-pill", (await ReadUserSettingsAsync(os)).BarLayout);

        await settings.Request("navigate", new SettingsNavigate("notifications"));
        var notifView = await settings.ReadChildViewAsync("workspace", Brain);
        var approvalsSlot = Slots(notifView.View).Single(node => node.GetProperty("neuronUri").GetString()!.EndsWith("/notify-approvals", StringComparison.Ordinal));
        Assert.True(approvalsSlot.GetProperty("props").GetProperty("isOn").GetBoolean());

        await Send(settings, "workspace/notify-jobs", new SetChecked(false));
        Assert.Contains((await ReadUserSettingsAsync(os)).Variables ?? [], v => v.Key == "settings.toggle.notify-jobs" && v.Value == "false");
        var toggleId = new NeuronId(Brain, "control.toggleSwitch", ScreenExtensions.ChildAddress(new NeuronId(Brain, "app.settings", "default"), "notify-jobs"));
        var toggleSignals = os.Journal(Brain).Signals(toggleId).Select(e => e.Signal).Where(s => s is not StateChanged and not ViewChanged).ToArray();
        Assert.Equal([new Toggled(false)], toggleSignals);

        await settings.Request("navigate", new SettingsNavigate("general"));
        await Send(settings, $"general/{SettingsControls.Language}", new DigitalBrain.UI.Commands.Select("Norsk"));
        await Send(settings, $"general/{SettingsControls.TimeZoneChoice}", new DigitalBrain.UI.Commands.Select("Europe/Oslo"));
        await Send(settings, $"general/{SettingsControls.DateFormatChoice}", new DigitalBrain.UI.Commands.Select("2026-10-17"));
        var stored = await ReadUserSettingsAsync(os);
        Assert.Equal(("Norsk", "Europe/Oslo", "2026-10-17"), (stored.Language, stored.TimeZone, stored.DateFormat));

        await settings.Request("filter", new SettingsFilter("  Ollama "));
        Assert.Equal("Ollama", settings.App.State.SearchQuery);
        await settings.Request("filter", new SettingsFilter(""));

        await settings.Request("navigate", new SettingsNavigate("team"));
        Assert.Contains(SettingsControls.FriendHandle, await settings.ReadChildJsonAsync("workspace", Brain), StringComparison.Ordinal);
        await Send(settings, ".", new SettingsInlineSave("friend-handle", "@grace"));
        Assert.Contains("Lookup: @grace not found", await settings.ReadChildJsonAsync("workspace", Brain), StringComparison.Ordinal);

        await Send(settings, ".", new SettingsInlineSave("friend-redeem", "not-a-code"));
        Assert.Contains("invalid_code", settings.App.LastRejection!.Rules);

        await settings.Request("set-variable", new SettingsSetVariable(SettingsControls.ManagedVariable, "quiet-hours"));
        await settings.Request("navigate", new SettingsNavigate("notifications"));
        var managedNotifView = await settings.ReadChildViewAsync("workspace", Brain);
        var quietSlot = Slots(managedNotifView.View).Single(node => node.GetProperty("neuronUri").GetString()!.EndsWith("/quiet-hours", StringComparison.Ordinal));
        Assert.True(quietSlot.GetProperty("props").GetProperty("locked").GetBoolean());
        Assert.Equal("Managed by your brain admin.", quietSlot.GetProperty("props").GetProperty("lockedReason").GetString());
        Assert.Equal(ControlProps.Disabled, (await Assert.ThrowsAsync<ActivationRefusedException>(() => Send(settings, "workspace/quiet-hours", new SetChecked(true)))).Reason);
    }

    [Fact]
    public async Task AiRolesReasoningVoiceAndVaultApiKeysEnforceCatalogAndSecretRedaction()
    {
        RecordingSettingsModelCatalog.Reset();
        var vault = new ReferenceSecretVaultPort();
        const string openAiRef = "secret://local/app.settings/default/api-keys/OPENAI_API_KEY";
        const string openRouterRef = "secret://local/app.settings/default/api-keys/OPENROUTER_API_KEY";
        const string xaiRef = "secret://local/app.settings/default/api-keys/XAI_API_KEY";
        const string rawOpenAi = "sk-live-openai-secret-never-in-state";
        const string rawOpenRouter = "sk-or-live-openrouter-secret-never-in-state";
        const string rawXai = "xai-live-grok-secret-never-in-state";
        vault.SetSecret(openAiRef, rawOpenAi);
        vault.SetSecret(openRouterRef, rawOpenRouter);
        vault.SetSecret(xaiRef, rawXai);

        var services = new ServiceCollection();
        services.AddSingleton<DigitalBrain.Capabilities.Secrets.ISecretVaultPort>(vault);
        await using var provider = services.BuildServiceProvider();

        try
        {
            await using var os = TestOS.Local(o => o.Services = provider).RegisterCatalog().Register<RecordingSettingsModelCatalog>();
            var settings = await Settings(os, "models");

            var modelsView = await settings.ReadChildViewAsync("models", Brain);
            var comboSlotKeys = Slots(modelsView.View)
                .Where(node => node.GetProperty("neuronUri").GetString()!.Contains("/control.comboBox/", StringComparison.Ordinal))
                .Select(node => { var uri = node.GetProperty("neuronUri").GetString()!; return uri[(uri.LastIndexOf('/') + 1)..]; })
                .ToArray();
            string[] expectedCombos =
            [
                SettingsControls.AiStackPreset,
                SettingsControls.RoleKey(ModelRole.Chat),
                SettingsControls.RoleKey(ModelRole.Think),
                SettingsControls.RoleKey(ModelRole.Fast),
                SettingsControls.ReasoningEffort,
                SettingsControls.RoleKey(ModelRole.Embed),
                SettingsControls.RoleKey(ModelRole.Image),
            ];
            Assert.Equal(expectedCombos, comboSlotKeys);

            // One label per row: the control carries no header, and the label is its automation name.
            var chatSlot = Slots(modelsView.View).Single(node =>
                node.GetProperty("neuronUri").GetString()!.EndsWith($"/{SettingsControls.RoleKey(ModelRole.Chat)}", StringComparison.Ordinal));
            Assert.Equal(string.Empty, chatSlot.GetProperty("props").GetProperty("header").GetString());
            Assert.Equal("Conversation", chatSlot.GetProperty("props").GetProperty("automationName").GetString());

            await Send(settings, $"models/{SettingsControls.ReasoningEffort}", new DigitalBrain.UI.Commands.Select("low"));
            await Send(settings, $"models/{SettingsControls.RoleKey(ModelRole.Think)}", new DigitalBrain.UI.Commands.Select("claude-opus-5"));
            var stored = await ReadUserSettingsAsync(os);
            Assert.Contains(stored.Variables ?? [], static v => v.Key == SettingsControls.ReasoningEffortVariable && v.Value == "low");
            Assert.Contains(stored.Roles ?? [], role => role.Role == ModelRole.Think && role.Model.Value == "claude-opus-5");

            await settings.Request("navigate", new SettingsNavigate("models", SubPage: "voice"));
            var voiceView = await settings.ReadChildViewAsync("models", Brain);
            Assert.Contains(Slots(voiceView.View), node =>
                node.GetProperty("neuronUri").GetString()!.EndsWith($"/{SettingsControls.VoicePersona}", StringComparison.Ordinal));
            await Send(settings, $"models/{SettingsControls.VoicePersona}", new DigitalBrain.UI.Commands.Select("Kore"));
            Assert.Contains((await ReadUserSettingsAsync(os)).Variables ?? [], static v => v.Key == SettingsControls.VoicePersonaVariable && v.Value == "Kore");

            // The roles that are not the main three live on the Model roles page.
            await settings.Request("navigate", new SettingsNavigate("models", SubPage: "roles"));
            var rolesView = await settings.ReadChildViewAsync("models", Brain);
            var hearKey = SettingsControls.RoleKey(ModelRole.Hear);
            var hearSlot = Slots(rolesView.View).Single(node => node.GetProperty("neuronUri").GetString()!.EndsWith($"/{hearKey}", StringComparison.Ordinal));
            var hearOptions = hearSlot.GetProperty("props").GetProperty("options").EnumerateArray().Select(o => o.GetProperty("id").GetString()!).ToArray();
            Assert.NotEmpty(hearOptions);
            Assert.All(hearOptions, id => Assert.True(KnownModels.Find(id)!.Can.HasFlag(Abilities.Hear)));

            foreach (var allow in new[] { false, true })
            {
                await settings.Request("set-variable", new SettingsSetVariable(ClientComputeConsentPolicy.SettingsVariableKey, allow ? "true" : "false"));
                await settings.Request("navigate", new SettingsNavigate("general", SubPage: "devices"));
                Assert.Equal(allow, ConsentIsOn((await settings.ReadChildViewAsync("devices", Brain)).View, ClientComputeConsentPolicy.SettingsToggleKey));
            }

            // Keys section: secret fields refuse raw values and unseal vault references without leaking raw keys
            await settings.Request("navigate", new SettingsNavigate("keys"));
            var keysView = await settings.ReadChildViewAsync("models", Brain);
            var anthropicFormKey = SettingsControls.ProviderKeyFormKey("anthropic");
            var form = Slots(keysView.View).Single(node => node.GetProperty("neuronUri").GetString()!.EndsWith("/" + anthropicFormKey, StringComparison.Ordinal));
            Assert.All(form.GetProperty("props").GetProperty("fields").EnumerateArray(), field => Assert.Equal("Secret", field.GetProperty("kind").GetString()));
            Assert.Equal(FormRefusals.SecretInValues, (await Assert.ThrowsAsync<ActivationRefusedException>(
                () => Send(settings, $"models/{anthropicFormKey}", new Submit(new Dictionary<string, string> { ["ANTHROPIC_API_KEY"] = "sk-ant-raw" })))).Reason);

            await Send(settings, $"models/{SettingsControls.ProviderKeyFormKey("openai")}", new Submit(new Dictionary<string, string>(), new Dictionary<string, string> { ["OPENAI_API_KEY"] = openAiRef }));
            await Send(settings, $"models/{SettingsControls.ProviderKeyFormKey("openrouter")}", new Submit(new Dictionary<string, string>(), new Dictionary<string, string> { ["OPENROUTER_API_KEY"] = openRouterRef }));
            await Send(settings, $"models/{SettingsControls.ProviderKeyFormKey("xai")}", new Submit(new Dictionary<string, string>(), new Dictionary<string, string> { ["XAI_API_KEY"] = xaiRef }));

            Assert.Contains(("openai", rawOpenAi), RecordingSettingsModelCatalog.SavedCredentials);
            Assert.Contains(("openrouter", rawOpenRouter), RecordingSettingsModelCatalog.SavedCredentials);
            Assert.Contains(("xai", rawXai), RecordingSettingsModelCatalog.SavedCredentials);
            var childJson = await settings.ReadChildJsonAsync("models", Brain);
            Assert.DoesNotContain(rawOpenAi, childJson, StringComparison.Ordinal);
            Assert.DoesNotContain(rawOpenRouter, childJson, StringComparison.Ordinal);
            Assert.DoesNotContain(rawXai, childJson, StringComparison.Ordinal);
        }
        finally
        {
            RecordingSettingsModelCatalog.Reset();
        }
    }

    [Fact]
    public async Task WebhooksTunnelSwitchEnforcesOwnerHomeBrainAndManagedGuards()
    {
        var folder = Directory.CreateTempSubdirectory("settings-tunnel-");
        try
        {
            var tunnel = new IntoChat.OS.Host.Webhooks.TunnelSwitch(managed: null, Path.Combine(folder.FullName, "tunnel.json"), homeBrain: Brain.Value);
            await using var p1 = new ServiceCollection().AddSingleton(tunnel).AddSingleton(InstallOwner.Is("local")).BuildServiceProvider();
            await using var os1 = TestOS.Local(o => o.Services = p1).RegisterCatalog();
            var s1 = await Settings(os1, "connections");
            Assert.True(tunnel.IsOn);
            await Send(s1, $"connections/{SettingsControls.WebhooksTunnel}", new SetChecked(false));
            Assert.False(tunnel.IsOn);
            Assert.False(new IntoChat.OS.Host.Webhooks.TunnelSwitch(managed: null, Path.Combine(folder.FullName, "tunnel.json")).IsOn);

            // Non-owner refused
            var t2 = new IntoChat.OS.Host.Webhooks.TunnelSwitch(managed: null, file: null, homeBrain: Brain.Value);
            await using var p2 = new ServiceCollection().AddSingleton(t2).AddSingleton(InstallOwner.Is("someone-else")).BuildServiceProvider();
            await using var os2 = TestOS.Local(o => o.Services = p2).RegisterCatalog();
            var s2 = await Settings(os2, "connections");
            Assert.Contains("owner only)", await s2.ReadChildJsonAsync("connections", Brain), StringComparison.Ordinal);
            await Assert.ThrowsAsync<ActivationRefusedException>(() => Send(s2, $"connections/{SettingsControls.WebhooksTunnel}", new SetChecked(false)));
            Assert.True(t2.IsOn);

            // Outside home brain refused
            var t3 = new IntoChat.OS.Host.Webhooks.TunnelSwitch(managed: null, file: null, homeBrain: "owner");
            await using var p3 = new ServiceCollection().AddSingleton(t3).AddSingleton(InstallOwner.Is("local")).BuildServiceProvider();
            await using var os3 = TestOS.Local(o => o.Services = p3).RegisterCatalog();
            var s3 = await Settings(os3, "connections");
            await Assert.ThrowsAsync<ActivationRefusedException>(() => Send(s3, $"connections/{SettingsControls.WebhooksTunnel}", new SetChecked(false)));

            // Managed tunnel refused
            var t4 = new IntoChat.OS.Host.Webhooks.TunnelSwitch(managed: false, file: null, homeBrain: Brain.Value);
            await using var p4 = new ServiceCollection().AddSingleton(t4).BuildServiceProvider();
            await using var os4 = TestOS.Local(o => o.Services = p4).RegisterCatalog();
            var s4 = await Settings(os4, "connections");
            Assert.Contains("(managed)", await s4.ReadChildJsonAsync("connections", Brain), StringComparison.Ordinal);
            await Assert.ThrowsAsync<ActivationRefusedException>(() => Send(s4, $"connections/{SettingsControls.WebhooksTunnel}", new SetChecked(true)));
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task AllowConnectedEngineeringToggleDefaultsOffAndPropagatesIndependentlyOfCodeSandbox()
    {
        RecordingDeviceLink.Reset();
        var engineeringConsent = new TestClientEngineeringConsent();
        var services = new ServiceCollection();
        services.AddSingleton<IClientEngineeringConsent>(engineeringConsent);
        await using var provider = services.BuildServiceProvider();

        try
        {
            await using var os = TestOS.Local(o => o.Services = provider)
                .RegisterCatalog()
                .Register<RecordingDeviceLink>();
            var settings = await Settings(os, "general", "devices");

            Assert.False(engineeringConsent.AllowConnectedEngineering);

            await Send(settings, "devices", new SettingsSetDeviceConsent(ClientComputeConsentPolicy.AllowConnectedEngineeringToggleKey, true));

            Assert.True(engineeringConsent.AllowConnectedEngineering);
            Assert.Equal([true], RecordingDeviceLink.EngineeringCalls);
            Assert.Empty(RecordingDeviceLink.Calls);

            var stored = await ReadUserSettingsAsync(os);
            Assert.Equal("true", stored.Variables!.Single(v => v.Key == ClientComputeConsentPolicy.AllowConnectedEngineeringVariableKey).Value);
        }
        finally
        {
            RecordingDeviceLink.Reset();
        }
    }

    // #698 F-1: every device consent is the owner's own press, a command to the screen that runs as their call, so the device link
    // (which admits only the owner present) takes it. Each of the four Devices consents and the Models & Billing one reaches it.
    [Fact]
    public async Task EachDeviceConsentReachesTheLinkForTheOwnerInPerson()
    {
        RecordingDeviceLink.Reset();
        try
        {
            await using var os = TestOS.Local().RegisterCatalog().Register<RecordingDeviceLink>();
            var settings = await Settings(os, "general", "devices");
            var sandbox = ClientComputeConsentPolicy.DefaultAllowClientCodeSandboxForCurrentPlatform();

            // The shell sends a switch's change to the switch (SetChecked); the devices screen answers it itself, in the same call,
            // because the switch carries the screen's command (ToggleSwitchProps.OnChange).
            var view0 = await settings.ReadChildViewAsync("devices", Brain);
            Assert.Equal("settings.set-device-consent", ConsentSwitch(view0.View, ClientComputeConsentPolicy.AllowConsoleToggleKey).GetProperty("onChange").GetProperty("signal").GetString());
            await Send(settings, $"devices/{ClientComputeConsentPolicy.SettingsToggleKey}", new SetChecked(!sandbox));
            await Send(settings, $"devices/{ClientComputeConsentPolicy.AllowWindowsFolderGatewayToggleKey}", new SetChecked(true));
            await Send(settings, $"devices/{ClientComputeConsentPolicy.AllowConsoleToggleKey}", new SetChecked(true));
            await Send(settings, $"devices/{ClientComputeConsentPolicy.AllowConnectedEngineeringToggleKey}", new SetChecked(true));

            Assert.Equal([!sandbox], RecordingDeviceLink.Calls);
            Assert.Equal([true], RecordingDeviceLink.FolderCalls);
            Assert.Equal([true], RecordingDeviceLink.ConsoleCalls);
            Assert.Equal([true], RecordingDeviceLink.EngineeringCalls);
            var view = await settings.ReadChildViewAsync("devices", Brain);
            Assert.True(ConsentIsOn(view.View, ClientComputeConsentPolicy.AllowConsoleToggleKey));
            Assert.False(ShowsConsentRefusal(settings));
        }
        finally { RecordingDeviceLink.Reset(); }
    }

    // #698 F-1: a member the brain was shared with, or a delegated caller, flipping the same switch is refused by the link; the switch
    // draws the old value again and Settings shows its rejection banner, instead of logging it at Debug.
    [Fact]
    public async Task AMemberOrADelegatedCallerIsRefusedAndShownTheRefusal()
    {
        RecordingDeviceLink.Reset();
        try
        {
            await using var os = TestOS.Local().RegisterCatalog().Register<RecordingDeviceLink>();
            var settings = await Settings(os, "general", "devices");
            var sandbox = ClientComputeConsentPolicy.DefaultAllowClientCodeSandboxForCurrentPlatform();
            DigitalBrain.Access.Caller[] refused =
            [
                TestCallers.Stand(os.Edge.Person("bob", "bob", Brain), DigitalBrain.Access.Standing.Member),
                TestCallers.With(os.Edge.Person("local", "local", Brain), DigitalBrain.Access.Standing.Owner, DigitalBrain.Access.Agency.Delegated.Undeclared("flow")),
            ];

            foreach (var caller in refused)
            {
                await SendAs(settings, caller, $"devices/{ClientComputeConsentPolicy.AllowConsoleToggleKey}", new SetChecked(true));
                Assert.True(ShowsConsentRefusal(settings));
            }
            Assert.Empty(RecordingDeviceLink.ConsoleCalls);
            var devices = await settings.ReadChildViewAsync("devices", Brain);
            Assert.False(ConsentIsOn(devices.View, ClientComputeConsentPolicy.AllowConsoleToggleKey));

            await settings.Request("navigate", new SettingsNavigate("general", SubPage: "devices"));
            foreach (var caller in refused)
            {
                await SendAs(settings, caller, $"devices/{ClientComputeConsentPolicy.SettingsToggleKey}", new SetChecked(!sandbox));
                Assert.True(ShowsConsentRefusal(settings));
            }
            Assert.Empty(RecordingDeviceLink.Calls);
            var devicesAfter = await settings.ReadChildViewAsync("devices", Brain);
            Assert.Equal(sandbox, ConsentIsOn(devicesAfter.View, ClientComputeConsentPolicy.SettingsToggleKey));
        }
        finally { RecordingDeviceLink.Reset(); }
    }

    // #698 (S-1, S-2): a real reaction flipping the switch, the kernel's own reaction caller run for the owner's press elsewhere, is
    // refused like any delegated caller: the device link is not called, the consent stays as it was, and Settings shows the refusal.
    [Fact]
    public async Task AReactionFlippingAConsentSwitchIsRefused()
    {
        RecordingDeviceLink.Reset();
        ConsentReactor.Seen.Clear();
        try
        {
            await using var os = TestOS.Local().RegisterCatalog().Register<RecordingDeviceLink>().Register<PokeSource>().Register<ConsentReactor>();
            var settings = await Settings(os, "general", "devices");
            var owner = TestCallers.Stand(os.Edge.Person("local", "local", Brain), DigitalBrain.Access.Standing.Owner);
            using (os.Edge.Enter(owner))
            {
                await os.Get<IScreen>(ConsentReactor.IdIn(Brain)).Read();
                // The owner's own press on another screen; the reactor hears its signal and flips the switch from its reaction.
                await os.Get<IScreen>(PokeSource.IdIn(Brain)).Request(new Poke());
            }
            await os.Idle();

            var (_, agency) = Assert.Single(ConsentReactor.Seen);
            var delegated = Assert.IsType<DigitalBrain.Access.Agency.Delegated>(agency);
            Assert.Equal("reaction", delegated.Delegate);
            Assert.Empty(RecordingDeviceLink.ConsoleCalls);
            var devices = await settings.ReadChildViewAsync("devices", Brain);
            Assert.False(ConsentIsOn(devices.View, ClientComputeConsentPolicy.AllowConsoleToggleKey));
            Assert.True(ShowsConsentRefusal(settings));
        }
        finally { RecordingDeviceLink.Reset(); }
    }

    [Signal("test.poke")]
    public sealed record Poke : Signal;

    [Signal("test.poked")]
    public sealed record Poked : Signal;

    public sealed record ProbeState
    {
        public int Count { get; init; }
    }

    // A screen whose owner press (Poke) publishes Poked.
    [Neuron("test.poke-source")]
    public sealed class PokeSource : Screen<ProbeState>
    {
        public static NeuronId IdIn(BrainId brain) => new(brain, "test.poke-source", "main");

        protected override View Render(ProbeState state) => new("Poke", new Text("poke"));

        [On]
        public Task OnPoke(Poke _) => Publish(new Poked());
    }

    // A screen that follows Poked and, in that reaction, flips the console consent switch through Settings, as the shell's /act would.
    [Neuron("test.consent-reactor")]
    public sealed class ConsentReactor : Screen<ProbeState>
    {
        public static List<(string What, DigitalBrain.Access.Agency Agency)> Seen { get; } = [];

        public static NeuronId IdIn(BrainId brain) => new(brain, "test.consent-reactor", "main");

        protected override async Task OnActivate(CancellationToken cancellationToken)
        {
            await base.OnActivate(cancellationToken);
            await Follow<PokeSource, Poked>("main");
        }

        protected override View Render(ProbeState state) => new("Reactor", new Text("reactor"));

        [On]
        public async Task OnPoked(Poked _)
        {
            Seen.Add(("poked", Context.Caller!.Agency));
            await Get<IScreen>(new NeuronId(Id.Brain, "app.settings", "default")).Dispatch(new Command(
                ClientComputeConsentPolicy.AllowConsoleToggleKey, "control.setChecked", JsonSerializer.SerializeToElement(new SetChecked(true), JsonSerializerOptions.Web)));
        }
    }

    // #698: listing the enrolled devices is the owner's read in person. Opening Devices (the owner's own navigation) and Refresh
    // devices (their own press) read it; a re-sync inside a reaction (a sub-screen's navigation) is refused the list and keeps the
    // rows it last read, so the Devices screen still shows the enrolled devices after a refresh.
    [Fact]
    public async Task TheDevicesScreenStillShowsTheEnrolledDevicesAfterARefresh()
    {
        RecordingEnrollment.Lists = 0;
        var configuration = new Microsoft.Extensions.Configuration.ConfigurationBuilder()
            .AddInMemoryCollection(new Dictionary<string, string?> { [IntoChat.OS.Host.Configuration.IntoChatOSNames.TopologyKey] = IntoChat.OS.Host.Configuration.IntoChatOSNames.TopologyCloud })
            .Build();
        var services = new ServiceCollection().AddSingleton<Microsoft.Extensions.Configuration.IConfiguration>(configuration);
        await using var provider = services.BuildServiceProvider();
        await using var os = TestOS.Local(o => o.Services = provider).RegisterCatalog().Register<RecordingEnrollment>();
        var settings = await Settings(os, "general", "devices");

        Assert.Contains("Ada", (await settings.ReadChildViewAsync("devices", Brain)).View.GetRawText(), StringComparison.Ordinal);
        var listed = RecordingEnrollment.Lists;
        Assert.True(listed > 0);

        // A sub-screen's own navigation re-syncs Devices from a reaction: the list is refused there, and the rows stay.
        await Send(settings, "devices", new SettingsNavigate("devices"));
        Assert.Contains("Ada", (await settings.ReadChildViewAsync("devices", Brain)).View.GetRawText(), StringComparison.Ordinal);

        // Refresh devices is the owner's own press: the list is read again.
        await Send(settings, "devices", new SettingsRefreshDevices());
        Assert.True(RecordingEnrollment.Lists > listed);
        Assert.Contains("Ada", (await settings.ReadChildViewAsync("devices", Brain)).View.GetRawText(), StringComparison.Ordinal);
    }

    [Neuron("devices.enrollment"), StatelessNeuron]
    private sealed class RecordingEnrollment : Neuron, IntoChat.OS.Modules.Devices.IDeviceEnrollment
    {
        public static int Lists { get; set; }

        // The enrollment neuron's own rule (DeviceEnrollmentNeuron): the brain's owner present in this brain.
        private void RequireOwnerPresent()
        {
            if (Context.Caller is not { Actor: DigitalBrain.Access.Actor.Person } caller || caller.Brain != Id.Brain || !caller.IsOwnerPresent)
            {
                throw new UnauthorizedAccessException("Only the brain's owner, acting as a person, may manage its devices.");
            }
        }

        public Task<Code> Mint() { RequireOwnerPresent(); return Task.FromResult(Code.New()); }
        public Task<IntoChat.OS.Modules.Devices.EnrolledDevice[]> List()
        {
            RequireOwnerPresent();
            Lists++;
            return Task.FromResult<IntoChat.OS.Modules.Devices.EnrolledDevice[]>([new("pc-ada", "Ada's PC", "thumb", DateTimeOffset.UnixEpoch)]);
        }
        public Task Revoke(string machineId) { RequireOwnerPresent(); return Task.CompletedTask; }
        public Task<IntoChat.OS.Modules.Devices.EnrollmentOutcome> Redeem(string codeHash, string machineId, string keyThumbprint, string machineName) => throw new NotSupportedException();
        public Task<bool> IsLive(string machineId, string keyThumbprint) => Task.FromResult(true);
    }

    private sealed class TestClientEngineeringConsent : IClientEngineeringConsent
    {
        private bool _allow;
        public bool AllowConnectedEngineering => _allow;
        public event Action<bool>? Changed;
        public void SetAllowConnectedEngineering(bool allow) { _allow = allow; Changed?.Invoke(allow); }
    }

    private sealed class TestClientCodeSandboxConsent(bool initial) : IClientCodeSandboxConsent
    {
        private bool _allow = initial;
        public bool AllowClientCodeSandbox => _allow;
        public bool HasExplicitOverride { get; private set; }
        public event Action<bool>? Changed;
        public bool Resolve(bool fallbackDefault) => HasExplicitOverride ? _allow : fallbackDefault;
        public void Set(bool allow) { _allow = allow; HasExplicitOverride = true; Changed?.Invoke(allow); }
    }

    [Neuron("devices.link"), StatelessNeuron]
    private sealed class RecordingDeviceLink : Neuron, IDeviceLink
    {
        public static List<bool> Calls { get; } = [];
        public static List<bool> EngineeringCalls { get; } = [];
        public static List<bool> FolderCalls { get; } = [];
        public static List<bool> ConsoleCalls { get; } = [];
        public static string[]? LastAdvertised { get; private set; }
        public static void Reset() { Calls.Clear(); EngineeringCalls.Clear(); FolderCalls.Clear(); ConsoleCalls.Clear(); LastAdvertised = null; }
        public Task<LinkStatus> Join(Uri server, Code code) => Task.FromResult(new LinkStatus(LinkState.Connected, server, "test-pc", null, AllowClientCodeSandbox: true));
        public Task<LinkStatus> Status() => Task.FromResult(new LinkStatus(LinkState.Connected, new Uri("https://cloud.test"), "test-pc", null, AllowClientCodeSandbox: true));
        // The device link's own rule (DeviceLinkNeuron): the brain's owner present in this brain, in person or through a declared
        // owner surface. A toggle that reaches the link any other way (a reaction, an app) is refused, as the real link refuses it.
        private void RequireOwnerPresent()
        {
            if (Context.Caller is not { Actor: DigitalBrain.Access.Actor.Person } caller || caller.Brain != Id.Brain || !caller.IsOwnerPresent)
            {
                throw new UnauthorizedAccessException("Only the brain's owner (or Settings acting for the owner) may change Connected Client Compute consent.");
            }
        }

        public Task<LinkStatus> SetAllowClientCodeSandbox(bool allow)
        {
            RequireOwnerPresent();
            Calls.Add(allow);
            LastAdvertised = [.. ClientComputeConsentPolicy.CapabilitiesFor(allow)];
            return Task.FromResult(new LinkStatus(LinkState.Connected, new Uri("https://cloud.test"), "test-pc", null, AllowClientCodeSandbox: allow, AdvertisedCapabilities: LastAdvertised));
        }
        public Task<LinkStatus> SetAllowWindowsFolderGateway(bool allow) { RequireOwnerPresent(); FolderCalls.Add(allow); return Status(); }
        public Task<LinkStatus> SetAllowConsole(bool allow) { RequireOwnerPresent(); ConsoleCalls.Add(allow); return Status(); }
        public Task<LinkStatus> SetAllowConnectedEngineering(bool allow) { RequireOwnerPresent(); EngineeringCalls.Add(allow); return Task.FromResult(new LinkStatus(LinkState.Connected, new Uri("https://cloud.test"), "test-pc", null, AllowClientCodeSandbox: true, AdvertisedCapabilities: ClientComputeConsentPolicy.CapabilitiesFor(true, false, false, allow), AllowConnectedEngineering: allow)); }
        public Task Leave() => Task.CompletedTask;
    }

    [Neuron("ai.models"), StatelessNeuron]
    private sealed class RecordingSettingsModelCatalog : Neuron, IModelCatalog
    {
        public static (ModelRole Role, ModelId Model)? LastSetRole { get; private set; }
        public static List<(string Provider, string Credential)> SavedCredentials { get; } = [];
        public static void Reset() { LastSetRole = null; SavedCredentials.Clear(); }
        public Task<ModelCard[]> List(Abilities need = Abilities.None) => Task.FromResult(KnownModels.All.Where(c => need == Abilities.None || (c.Can & need) == need).ToArray());
        public Task<ModelId> Pick(ModelRole role, ModelId? turn = null) => Task.FromResult(turn ?? KnownModels.Defaults.Device.GetValueOrDefault(role, KnownModels.Qwen35.Id));
        public Task SetRole(ModelRole role, ModelId model) { LastSetRole = (role, model); return Task.CompletedTask; }
        public Task<RoleMap> Roles() => Task.FromResult(KnownModels.Defaults);
        public Task<ModelAvailability[]> Availability() => Task.FromResult(KnownModels.All.Select(c => new ModelAvailability(c.Id, true, null)).ToArray());
        public Task SaveProviderCredential(string provider, string credentialValue) { SavedCredentials.Add((provider, credentialValue)); return Task.CompletedTask; }
    }
}
