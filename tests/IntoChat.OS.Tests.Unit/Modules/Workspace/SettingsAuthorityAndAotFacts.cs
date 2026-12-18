using System.Reflection;
using DigitalBrain;
using DigitalBrain.Access;
using DigitalBrain.Testing;
using IntoChat.OS.Apps.Settings;
using IntoChat.OS.Modules.Apps;
using IntoChat.OS.Modules.Identity.Contracts.Devices;
using IntoChat.OS.Modules.Identity.Devices;
using Microsoft.Extensions.DependencyInjection;

namespace IntoChat.OS.Tests.Unit.Modules.Workspace;

public sealed class SettingsAuthorityAndAotFacts
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public void UserSettingsNeuron_HasOwnerSurfaceAttribute()
    {
        var attr = typeof(UserSettingsNeuron).GetCustomAttribute<OwnerSurfaceAttribute>();
        Assert.NotNull(attr);
    }

    [Theory]
    [InlineData("settings.consent.allow-console")]
    [InlineData("authority.device.sandbox")]
    [InlineData("custody.master-key")]
    [InlineData("secret.openai.api-key")]
    [InlineData("SECRET.uppercase")]
    public async Task UserSettingsNeuron_RejectsReservedPrefixes_InSetVariableAndPatch(string reservedKey)
    {
        var brainId = new BrainId("settings-policy-brain");
        await using var os = TestOS.Local(o => o.DefaultBrain = brainId);
        os.Register<UserSettingsNeuron>();
        using var owner = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", brainId), Standing.Owner));
        var settings = os.Brain.Get<IUserSettings>(IUserSettings.DefaultKey);

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => settings.SetVariable(reservedKey, "true"));
        await Assert.ThrowsAsync<UnauthorizedAccessException>(() => settings.Patch(new PreferencesPatch(
            Variables: new Dictionary<string, string> { [reservedKey] = "true" })));

        // Non-reserved preference keys continue to work normally.
        var updated = await settings.SetVariable("ui.custom-hint", "ok");
        Assert.Contains(updated.Variables, v => v.Key == "ui.custom-hint" && v.Value == "ok");
    }

    [Fact]
    public async Task UserSettingsNeuron_EnforcesRequireSameBrain()
    {
        var ownerBrain = new BrainId("owner-brain");
        var otherBrain = new BrainId("other-brain");
        await using var os = TestOS.Local(o => o.DefaultBrain = ownerBrain);
        os.Register<UserSettingsNeuron>();
        IUserSettings settings;
        using (os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", ownerBrain), Standing.Owner)))
        {
            settings = os.Brain.Get<IUserSettings>(IUserSettings.DefaultKey);
        }

        using (os.Edge.Enter(os.Edge.Person("attacker", "attacker", otherBrain)))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => settings.SetVariable("ui.hint", "bad"));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => settings.Patch(new PreferencesPatch(DisplayName: "Hijacked")));
        }
    }

    [Fact]
    public async Task DeviceConsentNeuron_IsOwnerOnly_AndMigratesIdempotently()
    {
        Assert.NotNull(typeof(DeviceConsentNeuron).GetCustomAttribute<OwnerSurfaceAttribute>());

        var brainId = new BrainId("consent-brain");
        var otherBrain = new BrainId("other-consent-brain");
        await using var os = TestOS.Local(o => o.DefaultBrain = brainId);
        os.Register<DeviceConsentNeuron>();
        IDeviceAuthority authority;
        using (os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", brainId), Standing.Owner)))
        {
            authority = os.Brain.Get<IDeviceAuthority>(IDeviceAuthority.DefaultKey);

            var initial = await authority.Read();
            Assert.False(initial.MigratedFromLegacy);
            Assert.False(initial.AllowConsole);

            // First migration seeds legacy state and marks MigratedFromLegacy = true.
            var migrated = await authority.MigrateFromLegacy(new DeviceConsentState(
                AllowClientCodeSandbox: true,
                AllowConsole: true,
                MigratedFromLegacy: true));
            Assert.True(migrated.MigratedFromLegacy);
            Assert.True(migrated.AllowClientCodeSandbox);
            Assert.True(migrated.AllowConsole);

            // Second migration call is a no-op (idempotent).
            var second = await authority.MigrateFromLegacy(new DeviceConsentState(
                AllowClientCodeSandbox: false,
                AllowConsole: false,
                AllowLanMobile: true,
                MigratedFromLegacy: true));
            Assert.True(second.AllowClientCodeSandbox);
            Assert.True(second.AllowConsole);
            Assert.False(second.AllowLanMobile);

            // Explicit SetConsent updates state.
            var updated = await authority.SetConsent(DeviceConsentKeys.AllowConsole, false);
            Assert.False(updated.AllowConsole);
        }

        // Cross-brain caller is rejected.
        using (os.Edge.Enter(os.Edge.Person("attacker", "attacker", otherBrain)))
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => authority.SetConsent(DeviceConsentKeys.AllowConsole, true));
        }
    }

    [Fact]
    public async Task AppearanceSettingsNeuron_RoutesDeviceLayer_ToDevicePreferenceStore()
    {
        var brainId = new BrainId("appearance-device-brain");
        var deviceStore = new InMemoryDevicePreferenceStore();
        await using var sp = new ServiceCollection()
            .AddSingleton<IDevicePreferenceStore>(deviceStore)
            .BuildServiceProvider();
        await using var os = TestOS.Local(o =>
        {
            o.DefaultBrain = brainId;
            o.Services = sp;
        });
        os.Register<UserSettingsNeuron>();
        os.Register<AppearanceSettingsNeuron>();

        using var owner = os.Edge.Enter(TestCallers.Stand(os.Edge.Person("owner", "owner", brainId), Standing.Owner));
        var appearance = os.Brain.Get<IAppearanceSettings>(IAppearanceSettings.DefaultKey);
        var userSettings = os.Brain.Get<IUserSettings>(IUserSettings.DefaultKey);

        var baseline = await appearance.Read(Ct);
        var deviceNext = baseline with
        {
            Density = "compact",
            Motion = "reduced",
            Radius = "sharp",
            Tone = DesktopTone.Ink,
        };

        // Must not throw InvalidOperationException for AppearanceLayer.Device.
        await appearance.Apply(deviceNext, AppearanceLayer.Device, Ct);

        // Device store received the values.
        Assert.Equal("compact", await deviceStore.GetAsync(AppearanceSettingsKeys.Density, Ct));
        Assert.Equal("reduced", await deviceStore.GetAsync(AppearanceSettingsKeys.Motion, Ct));
        Assert.Equal("sharp", await deviceStore.GetAsync(AppearanceSettingsKeys.Radius, Ct));

        // Brain os.settings was NOT mutated for density/motion.
        var brainState = await userSettings.Read();
        Assert.DoesNotContain(brainState.Variables, v => v.Key == AppearanceSettingsKeys.Density && v.Value == "compact");

        // Reading back through AppearanceSettings overlays the device-layer values.
        var resolved = await appearance.Read(Ct);
        Assert.Equal("compact", resolved.Density);
        Assert.Equal("reduced", resolved.Motion);
        Assert.Equal("sharp", resolved.Radius);
        Assert.Equal(DesktopTone.Ink, resolved.Tone);
    }

    [Fact]
    public void SettingsJson_RegistersAllSettingsSignals()
    {
        var settingsAssembly = typeof(SettingsOpen).Assembly;
        var signalTypes = settingsAssembly
            .GetTypes()
            .Where(static t =>
                t.Namespace == typeof(SettingsOpen).Namespace
                && t.IsClass
                && !t.IsAbstract
                && t.GetCustomAttribute<SignalAttribute>() is not null)
            .OrderBy(static t => t.Name, StringComparer.Ordinal)
            .ToArray();

        Assert.NotEmpty(signalTypes);

        var missing = signalTypes
            .Where(static t => SettingsJson.Default.GetTypeInfo(t) is null)
            .Select(static t => t.Name)
            .ToArray();

        Assert.Empty(missing);
    }
}
