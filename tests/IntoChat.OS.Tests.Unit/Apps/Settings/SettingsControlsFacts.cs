using System.Text.Json;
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

    // The directory as Settings reads it for the install's owner: the home brain is owned by this principal, whose Owner
    // membership agrees. Every other identity call is outside these facts.
    private class InstallOwner : System.Reflection.DispatchProxy
    {
        private string _principal = "";

        public static IntoChat.OS.Modules.Identity.Contracts.Accounts.IIdentityClient Is(string principal)
        {
            var proxy = Create<IntoChat.OS.Modules.Identity.Contracts.Accounts.IIdentityClient, InstallOwner>();
            ((InstallOwner)(object)proxy)._principal = principal;
            return proxy;
        }

        protected override object? Invoke(System.Reflection.MethodInfo? method, object?[]? args) => method?.Name switch
        {
            "OwnerOfBrain" => Task.FromResult<DigitalBrain.Capabilities.Identity.Account?>(new DigitalBrain.Capabilities.Identity.Account
            {
                AccountId = _principal,
                OwnerPrincipalId = _principal,
                Name = _principal,
                CreatedAt = DateTimeOffset.UnixEpoch,
            }),
            "Membership" => Task.FromResult<DigitalBrain.Capabilities.Identity.Member?>(new DigitalBrain.Capabilities.Identity.Member
            {
                PrincipalId = _principal,
                AccountId = _principal,
                BrainId = (string)args![0]!,
                Role = DigitalBrain.Capabilities.Identity.MemberRole.Owner,
                DisplayName = _principal,
                JoinedAt = DateTimeOffset.UnixEpoch,
            }),
            _ => throw new NotSupportedException(method?.Name),
        };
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
        var workspace = new NeuronId(Brain, "settings.workspace", ScreenExtensions.ChildAddress(new NeuronId(Brain, "app.settings", "default"), "workspace"));
        var toggle = new NeuronId(Brain, "control.toggleSwitch", ScreenExtensions.ChildAddress(workspace, "notify-jobs"));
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
            var toggle = Slots(view.View).Single(node =>
                node.GetProperty("neuronUri").GetString()!.EndsWith("/" + ClientComputeConsentPolicy.SettingsToggleKey, StringComparison.Ordinal));
            Assert.Equal(allow, toggle.GetProperty("props").GetProperty("isOn").GetBoolean());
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

            await Send(settings, $"devices/{ClientComputeConsentPolicy.SettingsToggleKey}", new SetChecked(current));
            Assert.Empty(RecordingDeviceLink.Calls);

            await Send(settings, $"devices/{ClientComputeConsentPolicy.SettingsToggleKey}", new SetChecked(!current));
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
        var form = Slots(view.View).Single(node => node.GetProperty("neuronUri").GetString()!.EndsWith("/" + SettingsControls.ApiKeys, StringComparison.Ordinal));
        Assert.Contains("/control.form/", form.GetProperty("neuronUri").GetString()!, StringComparison.Ordinal);
        Assert.All(form.GetProperty("props").GetProperty("fields").EnumerateArray(), field => Assert.Equal("Secret", field.GetProperty("kind").GetString()));
        Assert.DoesNotContain("ui.form", view.View.GetRawText(), StringComparison.Ordinal);

        const string key = "sk-ant-" + "raw-key-never-journaled";
        var refused = await Assert.ThrowsAsync<ActivationRefusedException>(
            () => Send(settings, $"models/{SettingsControls.ApiKeys}", new Submit(new Dictionary<string, string> { ["ANTHROPIC_API_KEY"] = key })));
        Assert.Equal(FormRefusals.SecretInValues, refused.Reason);

        var reference = "secret://local/app.settings/default/api-keys/ANTHROPIC_API_KEY";
        await Send(settings, $"models/{SettingsControls.ApiKeys}", new Submit(new Dictionary<string, string>(), new Dictionary<string, string> { ["ANTHROPIC_API_KEY"] = reference }));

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

            await Send(settings, $"models/{SettingsControls.ApiKeys}", new Submit(
                new Dictionary<string, string>(),
                new Dictionary<string, string>
                {
                    ["OPENAI_API_KEY"] = openAiRef,
                    ["OPENROUTER_API_KEY"] = openRouterRef,
                    ["XAI_API_KEY"] = xaiRef,
                }));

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
        var toggleSlot = Slots(view.View).Single(node =>
            node.GetProperty("neuronUri").GetString()!.EndsWith("/" + ClientComputeConsentPolicy.SettingsToggleKey, StringComparison.Ordinal));

        Assert.Equal(expectedDefault, toggleSlot.GetProperty("props").GetProperty("isOn").GetBoolean());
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

            await Send(settings, $"models/{ClientComputeConsentPolicy.SettingsToggleKey}", new SetChecked(false));

            Assert.False(consentStore.AllowClientCodeSandbox);
            Assert.Equal([false], RecordingDeviceLink.Calls);
            var storedOff = await ReadUserSettingsAsync(os);
            Assert.Equal("false", storedOff.Variables!.Single(v => v.Key == ClientComputeConsentPolicy.SettingsVariableKey).Value);

            await Send(settings, $"models/{ClientComputeConsentPolicy.SettingsToggleKey}", new SetChecked(true));

            Assert.True(consentStore.AllowClientCodeSandbox);
            Assert.Equal([false, true], RecordingDeviceLink.Calls);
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
        var tunnel = new IntoChat.OS.Host.Webhooks.TunnelSwitch(managed: null, Path.Combine(folder.FullName, "tunnel.json"));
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
        var tunnel = new IntoChat.OS.Host.Webhooks.TunnelSwitch(managed: null, file: null);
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

    // When configuration fixes the tunnel, Settings shows it as managed and refuses to change it.
    [Fact]
    public async Task AConfiguredWebhooksTunnelIsManagedAndCannotBeToggled()
    {
        var tunnel = new IntoChat.OS.Host.Webhooks.TunnelSwitch(managed: false, file: null);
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

            await Send(settings, $"devices/{ClientComputeConsentPolicy.AllowConnectedEngineeringToggleKey}", new SetChecked(true));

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
        public static void Reset() { Calls.Clear(); EngineeringCalls.Clear(); }
        public Task<LinkStatus> Join(Uri server, Code code) => Task.FromResult(new LinkStatus(LinkState.Connected, server, "test-pc", null, AllowClientCodeSandbox: true));
        public Task<LinkStatus> Status() => Task.FromResult(new LinkStatus(LinkState.Connected, new Uri("https://cloud.test"), "test-pc", null, AllowClientCodeSandbox: true));
        public Task<LinkStatus> SetAllowClientCodeSandbox(bool allow) { Calls.Add(allow); return Task.FromResult(new LinkStatus(LinkState.Connected, new Uri("https://cloud.test"), "test-pc", null, AllowClientCodeSandbox: allow, AdvertisedCapabilities: ClientComputeConsentPolicy.CapabilitiesFor(allow))); }
        public Task<LinkStatus> SetAllowConnectedEngineering(bool allow) { EngineeringCalls.Add(allow); return Task.FromResult(new LinkStatus(LinkState.Connected, new Uri("https://cloud.test"), "test-pc", null, AllowClientCodeSandbox: true, AdvertisedCapabilities: ClientComputeConsentPolicy.CapabilitiesFor(true, false, false, allow), AllowConnectedEngineering: allow)); }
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
