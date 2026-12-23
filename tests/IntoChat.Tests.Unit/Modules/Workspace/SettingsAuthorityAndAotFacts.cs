using System.Reflection;
using DigitalBrain;
using IntoChat.Access;
using IntoChat.Testing;
using IntoChat.Apps.Settings;
using IntoChat.Modules.Apps;
using IntoChat.Modules.Devices.Contracts;
using IntoChat.Modules.Identity.Devices;

namespace IntoChat.Tests.Unit.Modules.Workspace;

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
        await using var os = TestHost.Local(o => o.DefaultBrain = brainId);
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
        await using var os = TestHost.Local(o => o.DefaultBrain = ownerBrain);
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
        await using var os = TestHost.Local(o => o.DefaultBrain = brainId);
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
