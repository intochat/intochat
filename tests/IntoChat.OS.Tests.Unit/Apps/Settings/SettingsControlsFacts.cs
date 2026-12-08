using System.Text.Json;
using Microsoft.Extensions.Configuration;
using DigitalBrain;
using DigitalBrain.Neurons;
using DigitalBrain.Testing;
using DigitalBrain.UI;
using DigitalBrain.UI.Commands;
using DigitalBrain.Units;
using IntoChat.OS.Apps.Settings;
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
    public async Task Toggling_a_setting_through_its_ToggleSwitch_slot_updates_the_preference()
    {
        await using var os = TestOS.Local().RegisterCatalog();
        var settings = await Settings(os, "desktop");

        await Send(settings, "general/bar-clock", new SetChecked(false));
        var storedOff = await ReadUserSettingsAsync(os);
        Assert.Contains(storedOff.Variables ?? [], v => v.Key == "settings.toggle.bar-clock" && v.Value == "false");

        await Send(settings, "general/bar-clock", new SetChecked(true));
        var storedOn = await ReadUserSettingsAsync(os);
        Assert.Contains(storedOn.Variables ?? [], v => v.Key == "settings.toggle.bar-clock" && v.Value == "true");
    }

    [Fact]
    public async Task The_switch_draws_the_preference_from_its_props()
    {
        await using var os = TestOS.Local().RegisterCatalog();
        var settings = await Settings(os, "notifications");

        var view = await settings.ReadChildViewAsync("workspace", Brain);
        var slot = Slots(view.View).Single(node => node.GetProperty("neuronUri").GetString()!.EndsWith("/notify-approvals", StringComparison.Ordinal));

        Assert.True(slot.GetProperty("props").GetProperty("isOn").GetBoolean());
    }

    [Fact]
    public async Task A_toggle_updates_the_preference_without_anything_pushed_to_the_switch()
    {
        await using var os = TestOS.Local().RegisterCatalog();
        var settings = await Settings(os, "notifications");

        await Send(settings, "workspace/notify-jobs", new SetChecked(false));

        var stored = await ReadUserSettingsAsync(os);
        Assert.Contains(stored.Variables ?? [], v => v.Key == "settings.toggle.notify-jobs" && v.Value == "false");
        var settingsId = new NeuronId(Brain, "app.settings", "default");
        var toggle = new NeuronId(Brain, "control.toggleSwitch", ScreenExtensions.ChildAddress(settingsId, "notify-jobs"));
        var signals = os.Journal(Brain).Signals(toggle).Select(entry => entry.Signal)
            .Where(signal => signal is not StateChanged and not ViewChanged).ToArray();
        Assert.Equal([new Toggled(false)], signals);
    }

    [Fact]
    public async Task The_AI_section_hydrates_allow_client_code_sandbox_from_the_persisted_variable()
    {
        await using var os = TestOS.Local().RegisterCatalog();
        var settings = await Settings(os, "models");

        foreach (var allow in new[] { false, true })
        {
            await settings.Request("set-variable", new SettingsSetVariable(ClientComputeConsentPolicy.SettingsVariableKey, allow ? "true" : "false"));
            await settings.Request("navigate", new SettingsNavigate("models"));
            var view = await settings.ReadChildViewAsync("models", Brain);
            Assert.Equal(allow, ConsentIsOn(view.View, ClientComputeConsentPolicy.SettingsToggleKey));
        }
    }

    [Fact]
    public async Task A_device_toggle_that_did_not_change_touches_neither_the_variable_nor_the_device_link()
    {
        RecordingDeviceLink.Reset();
        try
        {
            await using var os = TestOS.Local().RegisterCatalog().Register<RecordingDeviceLink>();
            var settings = await Settings(os, "general", "devices");
            var current = ClientComputeConsentPolicy.DefaultAllowClientCodeSandboxForCurrentPlatform();

            await Send(settings, "devices", new SettingsSetDeviceConsent(ClientComputeConsentPolicy.SettingsToggleKey, current));
            Assert.Empty(RecordingDeviceLink.Calls);

            await Send(settings, "devices", new SettingsSetDeviceConsent(ClientComputeConsentPolicy.SettingsToggleKey, !current));
            Assert.Equal([!current], RecordingDeviceLink.Calls);
        }
        finally
        {
            RecordingDeviceLink.Reset();
        }
    }

    [Fact]
    public async Task Choosing_a_bar_layout_through_its_ComboBox_slot_saves_it()
    {
        await using var os = TestOS.Local().RegisterCatalog();
        var settings = await Settings(os, "desktop");

        await Send(settings, "general/bar-layout", new DigitalBrain.UI.Commands.Select("compact-pill"));

        var stored = await ReadUserSettingsAsync(os);
        Assert.Equal("compact-pill", stored.BarLayout);
    }

    [Fact]
    public async Task Submitting_the_settings_form_stores_values()
    {
        await using var os = TestOS.Local().RegisterCatalog();
        var settings = await Settings(os, "general");

        await Send(settings, "general/regional", new Submit(new Dictionary<string, string>
        {
            ["displayName"] = "Ada",
            ["language"] = "Ukrainian",
            ["timeZone"] = "Europe/Kyiv",
            ["dateFormat"] = "2026-11-18",
        }));

        var stored = await ReadUserSettingsAsync(os);
        Assert.Equal("Ada", stored.DisplayName);
        Assert.Equal("Ukrainian", stored.Language);
        Assert.Equal("Europe/Kyiv", stored.TimeZone);
        Assert.Equal("2026-11-18", stored.DateFormat);
    }

    [Fact]
    public async Task The_friend_handle_form_on_people_and_team_looks_the_handle_up()
    {
        await using var os = TestOS.Local().RegisterCatalog();
        var settings = await Settings(os, "team");
        Assert.Contains(SettingsControls.FriendHandle, await settings.ReadChildJsonAsync("workspace", Brain), StringComparison.Ordinal);
        Assert.Contains(SettingsControls.FriendRedeem, await settings.ReadChildJsonAsync("workspace", Brain), StringComparison.Ordinal);

        await Send(settings, $"workspace/{SettingsControls.FriendHandle}", new Submit(new Dictionary<string, string> { ["handle"] = "@grace" }));

        Assert.Contains("Lookup: @grace not found", await settings.ReadChildJsonAsync("workspace", Brain), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_friend_code_form_hands_the_code_to_settings_which_refuses_a_bad_one()
    {
        await using var os = TestOS.Local().RegisterCatalog();
        var settings = await Settings(os, "team");

        await Send(settings, $"workspace/{SettingsControls.FriendRedeem}", new Submit(new Dictionary<string, string> { ["code"] = "not-a-code" }));

        Assert.NotNull(settings.App.LastRejection);
        Assert.Equal("redeem-friend-code", settings.App.LastRejection!.Operation);
        Assert.Contains("invalid_code", settings.App.LastRejection.Rules);
    }

    [Fact]
    public async Task Search_filters_as_the_person_types()
    {
        await using var os = TestOS.Local().RegisterCatalog();
        var settings = await Settings(os, "general");

        await settings.Request("filter", new SettingsFilter("  Ollama "));

        Assert.Equal("Ollama", settings.App.State.SearchQuery);
    }

    [Fact]
    public async Task A_managed_setting_is_drawn_disabled_and_refuses()
    {
        await using var os = TestOS.Local().RegisterCatalog().RegisterSettingsSubScreens();
        var settings = await os.Install<SettingsApp>();
        await settings.Request("set-variable", new SettingsSetVariable(SettingsControls.ManagedVariable, "quiet-hours"));
        await settings.Request("navigate", new SettingsNavigate("notifications"));

        var refused = await Assert.ThrowsAsync<ActivationRefusedException>(() => Send(settings, "workspace/quiet-hours", new SetChecked(true)));

        Assert.Equal(ControlProps.Disabled, refused.Reason);
    }

    [Fact]
    public async Task The_API_keys_form_is_a_control_form_child_whose_secrets_arrive_only_as_vault_references()
    {
        await using var os = TestOS.Local().RegisterCatalog();
        var settings = await Settings(os, "keys");

        var view = await settings.ReadChildViewAsync("models", Brain);
        var anthropicFormKey = SettingsControls.ProviderKeyFormKey("anthropic");
        var form = Slots(view.View).Single(node => node.GetProperty("neuronUri").GetString()!.EndsWith("/" + anthropicFormKey, StringComparison.Ordinal));
        Assert.Contains("/control.form/", form.GetProperty("neuronUri").GetString()!, StringComparison.Ordinal);
        Assert.All(form.GetProperty("props").GetProperty("fields").EnumerateArray(), field => Assert.Equal("Secret", field.GetProperty("kind").GetString()));
        Assert.DoesNotContain("ui.form", view.View.GetRawText(), StringComparison.Ordinal);

        const string key = "sk-ant-" + "raw-key-never-journaled";
        var refused = await Assert.ThrowsAsync<ActivationRefusedException>(
            () => Send(settings, $"models/{anthropicFormKey}", new Submit(new Dictionary<string, string> { ["ANTHROPIC_API_KEY"] = key })));
        Assert.Equal(FormRefusals.SecretInValues, refused.Reason);

        var reference = "secret://local/app.settings/default/api-keys/ANTHROPIC_API_KEY";
        await Send(settings, $"models/{anthropicFormKey}", new Submit(new Dictionary<string, string>(), new Dictionary<string, string> { ["ANTHROPIC_API_KEY"] = reference }));

        Assert.DoesNotContain(key, JsonSerializer.Serialize(settings.App.State), StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_form_value_over_its_limit_is_refused()
    {
        await using var os = TestOS.Local().RegisterCatalog();
        var settings = await Settings(os, "general");

        var refused = await Assert.ThrowsAsync<ActivationRefusedException>(
            () => Send(settings, "general/regional", new Submit(new Dictionary<string, string> { ["displayName"] = new string('a', 65) })));

        Assert.Equal(FormRefusals.TooLong, refused.Reason);
    }

    [Fact]
    public async Task TheAiSectionDrawsOneComboPerRole()
    {
        await using var os = TestOS.Local().RegisterCatalog();
        var settings = await Settings(os, "models");

        var view = await settings.ReadChildViewAsync("models", Brain);
        var comboSlotKeys = Slots(view.View)
            .Where(node => node.GetProperty("neuronUri").GetString()!.Contains("/control.comboBox/", StringComparison.Ordinal))
            .Select(node =>
            {
                var uri = node.GetProperty("neuronUri").GetString()!;
                return uri[(uri.LastIndexOf('/') + 1)..];
            })
            .ToArray();

        string[] expected =
        [
            SettingsControls.AiStackPreset,
            .. Enum.GetValues<ModelRole>().Select(SettingsControls.RoleKey),
            SettingsControls.ReasoningEffort,
            SettingsControls.VoicePersona,
        ];
        Assert.Equal(expected, comboSlotKeys);
    }

    [Fact]
    public async Task SealingApiKeysUnsealsSecretRefAndPersistsToModelCatalogWithoutLeakingRawKey()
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
            await using var os = TestOS.Local(o => o.Services = provider)
                .RegisterCatalog()
                .Register<RecordingSettingsModelCatalog>();
            var settings = await Settings(os, "keys");

            await Send(settings, $"models/{SettingsControls.ProviderKeyFormKey("openai")}", new Submit(
                new Dictionary<string, string>(),
                new Dictionary<string, string> { ["OPENAI_API_KEY"] = openAiRef }));
            await Send(settings, $"models/{SettingsControls.ProviderKeyFormKey("openrouter")}", new Submit(
                new Dictionary<string, string>(),
                new Dictionary<string, string> { ["OPENROUTER_API_KEY"] = openRouterRef }));
            await Send(settings, $"models/{SettingsControls.ProviderKeyFormKey("xai")}", new Submit(
                new Dictionary<string, string>(),
                new Dictionary<string, string> { ["XAI_API_KEY"] = xaiRef }));

            Assert.Contains(("openai", rawOpenAi), RecordingSettingsModelCatalog.SavedCredentials);
            Assert.Contains(("openrouter", rawOpenRouter), RecordingSettingsModelCatalog.SavedCredentials);
            Assert.Contains(("xai", rawXai), RecordingSettingsModelCatalog.SavedCredentials);
            Assert.DoesNotContain(RecordingSettingsModelCatalog.SavedCredentials, static c => c.Provider == "anthropic");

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
    public async Task ReasoningEffortAndVoicePersonaCombosPersistToUserSettings()
    {
        await using var os = TestOS.Local().RegisterCatalog();
        var settings = await Settings(os, "models");

        await Send(settings, $"models/{SettingsControls.ReasoningEffort}", new DigitalBrain.UI.Commands.Select("low"));
        await Send(settings, $"models/{SettingsControls.VoicePersona}", new DigitalBrain.UI.Commands.Select("Kore"));

        var stored = await ReadUserSettingsAsync(os);
        Assert.Contains(stored.Variables ?? [], static v => v.Key == SettingsControls.ReasoningEffortVariable && v.Value == "low");
        Assert.Contains(stored.Variables ?? [], static v => v.Key == SettingsControls.VoicePersonaVariable && v.Value == "Kore");
    }

    [Fact]
    public async Task TheHearComboOffersOnlyHearCards()
    {
        await using var os = TestOS.Local().RegisterCatalog();
        var settings = await Settings(os, "models");

        var view = await settings.ReadChildViewAsync("models", Brain);
        var hearKey = SettingsControls.RoleKey(ModelRole.Hear);
        var hearSlot = Slots(view.View).Single(node => node.GetProperty("neuronUri").GetString()!.EndsWith($"/{hearKey}", StringComparison.Ordinal));
        var options = hearSlot.GetProperty("props").GetProperty("options").EnumerateArray()
            .Select(o => o.GetProperty("id").GetString()!)
            .ToArray();

        Assert.NotEmpty(options);
        Assert.All(options, id => Assert.True(KnownModels.Find(id)!.Can.HasFlag(Abilities.Hear)));
    }

    [Fact]
    public async Task ChangingARoleComboSetsTheRole()
    {
        RecordingSettingsModelCatalog.Reset();
        try
        {
            await using var os = TestOS.Local()
                .RegisterCatalog()
                .Register<RecordingSettingsModelCatalog>();
            var settings = await Settings(os, "models");

            await Send(settings, $"models/{SettingsControls.RoleKey(ModelRole.Think)}", new DigitalBrain.UI.Commands.Select("claude-opus-5"));

            Assert.NotNull(RecordingSettingsModelCatalog.LastSetRole);
            Assert.Equal((ModelRole.Think, "claude-opus-5"), (RecordingSettingsModelCatalog.LastSetRole!.Value.Role, RecordingSettingsModelCatalog.LastSetRole.Value.Model.Value));
        }
        finally
        {
            RecordingSettingsModelCatalog.Reset();
        }
    }

    [Fact]
    public void OldSettingsStateWithAvailableModelsStillLoads()
    {
        const string oldStateJsonWithAvailableModels = """
            {
              "title": "Settings",
              "status": "Settings",
              "displayName": "Ada",
              "theme": "dark",
              "defaultModel": "qwen3.5:4b",
              "section": "models",
              "availableModels": [
                { "id": "qwen3.5:4b", "label": "Qwen 3.5 4B", "available": true, "providerLabel": "Ollama (Local GPU)" }
              ]
            }
            """;

        var loaded = JsonSerializer.Deserialize<SettingsAppState>(oldStateJsonWithAvailableModels, JsonSerializerOptions.Web);

        Assert.NotNull(loaded);
        Assert.Equal("models", loaded.Section);
        Assert.Equal("Settings", loaded.Title);
    }

    [Fact]
    public async Task TheModelsSectionRendersAllowClientCodeSandboxToggleWithPlatformDefault()
    {
        await using var os = TestOS.Local().RegisterCatalog();
        var settings = await Settings(os, "models");

        var expectedDefault = ClientComputeConsentPolicy.DefaultAllowClientCodeSandboxForCurrentPlatform();
        var view = await settings.ReadChildViewAsync("models", Brain);

        Assert.Equal(expectedDefault, ConsentIsOn(view.View, ClientComputeConsentPolicy.SettingsToggleKey));
        Assert.Contains(IWorkspaceSandbox.CapabilityId, view.View.GetRawText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task TogglingAllowClientCodeSandboxPropagatesToConsentStoreUserSettingsAndDeviceLink()
    {
        RecordingDeviceLink.Reset();
        var consentStore = new TestClientCodeSandboxConsent(ClientComputeConsentPolicy.DefaultAllowClientCodeSandboxForCurrentPlatform());
        var services = new ServiceCollection();
        services.AddSingleton<IClientCodeSandboxConsent>(consentStore);
        await using var provider = services.BuildServiceProvider();

        try
        {
            await using var os = TestOS.Local(o => o.Services = provider)
                .RegisterCatalog()
                .Register<RecordingDeviceLink>();
            var settings = await Settings(os, "models");

            await Send(settings, "models", new SettingsSetDeviceConsent(ClientComputeConsentPolicy.SettingsToggleKey, false));

            Assert.False(consentStore.AllowClientCodeSandbox);
            Assert.Equal([false], RecordingDeviceLink.Calls);
            // F-1: the press from Models & Billing changed what the link advertises.
            Assert.DoesNotContain(IWorkspaceSandbox.CapabilityId, RecordingDeviceLink.LastAdvertised ?? []);
            var storedOff = await ReadUserSettingsAsync(os);
            Assert.Equal("false", storedOff.Variables!.Single(v => v.Key == ClientComputeConsentPolicy.SettingsVariableKey).Value);

            await Send(settings, "models", new SettingsSetDeviceConsent(ClientComputeConsentPolicy.SettingsToggleKey, true));

            Assert.True(consentStore.AllowClientCodeSandbox);
            Assert.Equal([false, true], RecordingDeviceLink.Calls);
            Assert.Contains(IWorkspaceSandbox.CapabilityId, RecordingDeviceLink.LastAdvertised ?? []);
            var storedOn = await ReadUserSettingsAsync(os);
            Assert.Equal("true", storedOn.Variables!.Single(v => v.Key == ClientComputeConsentPolicy.SettingsVariableKey).Value);
        }
        finally
        {
            RecordingDeviceLink.Reset();
        }
    }

    // Settings > Connections shows the webhooks-tunnel switch on (the owner's default), and a person switching it off flips the
    // machine's TunnelSwitch and keeps that choice.
    [Fact]
    public async Task TheWebhooksTunnelSwitchStartsOnAndAPersonTurnsItOffInConnections()
    {
        var folder = Directory.CreateTempSubdirectory("settings-tunnel-");
        var tunnel = new IntoChat.OS.Host.Webhooks.TunnelSwitch(managed: null, Path.Combine(folder.FullName, "tunnel.json"), homeBrain: Brain.Value);
        var services = new ServiceCollection();
        services.AddSingleton(tunnel);
        services.AddSingleton(InstallOwner.Is("local"));
        await using var provider = services.BuildServiceProvider();
        try
        {
            await using var os = TestOS.Local(o => o.Services = provider).RegisterCatalog();
            var settings = await Settings(os, "connections");
            var wire = await settings.ReadChildJsonAsync("connections", Brain);
            Assert.Contains(SettingsControls.WebhooksTunnel, wire, StringComparison.Ordinal);
            Assert.True(tunnel.IsOn);

            await Send(settings, $"connections/{SettingsControls.WebhooksTunnel}", new SetChecked(false));

            Assert.False(tunnel.IsOn);
            Assert.False(new IntoChat.OS.Host.Webhooks.TunnelSwitch(managed: null, Path.Combine(folder.FullName, "tunnel.json")).IsOn);
        }
        finally
        {
            folder.Delete(recursive: true);
        }
    }

    // The switch is machine-wide, so only the install's owner (the verified owner of its home brain) may change it; anyone else
    // sees it read-only and the control refuses the change.
    [Fact]
    public async Task OnlyTheInstallOwnerMayChangeTheWebhooksTunnel()
    {
        var tunnel = new IntoChat.OS.Host.Webhooks.TunnelSwitch(managed: null, file: null, homeBrain: Brain.Value);
        var services = new ServiceCollection();
        services.AddSingleton(tunnel);
        services.AddSingleton(InstallOwner.Is("someone-else"));
        await using var provider = services.BuildServiceProvider();
        await using var os = TestOS.Local(o => o.Services = provider).RegisterCatalog();
        var settings = await Settings(os, "connections");
        Assert.Contains("owner only)", await settings.ReadChildJsonAsync("connections", Brain), StringComparison.Ordinal);

        await Assert.ThrowsAsync<DigitalBrain.Units.ActivationRefusedException>(() => Send(settings, $"connections/{SettingsControls.WebhooksTunnel}", new SetChecked(false)));

        Assert.True(tunnel.IsOn);
    }

    // The owner of the install acting in another brain does not hold the machine's switch there: it is the home brain's.
    [Fact]
    public async Task TheWebhooksTunnelIsReadOnlyOutsideTheInstallsHomeBrain()
    {
        var tunnel = new IntoChat.OS.Host.Webhooks.TunnelSwitch(managed: null, file: null, homeBrain: "owner");
        var services = new ServiceCollection();
        services.AddSingleton(tunnel);
        services.AddSingleton(InstallOwner.Is("local"));
        await using var provider = services.BuildServiceProvider();
        await using var os = TestOS.Local(o => o.Services = provider).RegisterCatalog();
        var settings = await Settings(os, "connections");

        await Assert.ThrowsAsync<DigitalBrain.Units.ActivationRefusedException>(() => Send(settings, $"connections/{SettingsControls.WebhooksTunnel}", new SetChecked(false)));

        Assert.True(tunnel.IsOn);
    }

    // When configuration fixes the tunnel, Settings shows it as managed and refuses to change it.
    [Fact]
    public async Task AConfiguredWebhooksTunnelIsManagedAndCannotBeToggled()
    {
        var tunnel = new IntoChat.OS.Host.Webhooks.TunnelSwitch(managed: false, file: null, homeBrain: Brain.Value);
        var services = new ServiceCollection();
        services.AddSingleton(tunnel);
        await using var provider = services.BuildServiceProvider();
        await using var os = TestOS.Local(o => o.Services = provider).RegisterCatalog();
        var settings = await Settings(os, "connections");
        Assert.Contains("(managed)", await settings.ReadChildJsonAsync("connections", Brain), StringComparison.Ordinal);

        // The managed switch is drawn disabled, so the control itself refuses the change.
        await Assert.ThrowsAsync<DigitalBrain.Units.ActivationRefusedException>(() => Send(settings, $"connections/{SettingsControls.WebhooksTunnel}", new SetChecked(true)));

        Assert.False(tunnel.IsOn);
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

            await settings.Request("navigate", new SettingsNavigate("models"));
            foreach (var caller in refused)
            {
                await SendAs(settings, caller, $"models/{ClientComputeConsentPolicy.SettingsToggleKey}", new SetChecked(!sandbox));
                Assert.True(ShowsConsentRefusal(settings));
            }
            Assert.Empty(RecordingDeviceLink.Calls);
            var models = await settings.ReadChildViewAsync("models", Brain);
            Assert.Equal(sandbox, ConsentIsOn(models.View, ClientComputeConsentPolicy.SettingsToggleKey));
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
