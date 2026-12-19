using DigitalBrain.Access;
using DigitalBrain.Capabilities;
using DigitalBrain.Capabilities.Connections.Connectors;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Connections.Sealing;
using DigitalBrain.Capabilities.Secrets;
using DigitalBrain.Runtime.Orleans.Capabilities;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Modules.Identity.Contracts.Integrations;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Identity.Integrations;

[GenerateSerializer, Alias("integration.registration.state")]
internal sealed class IntegrationState
{
    [Id(0)] public KeyValuePair<string, SealedSecret>[] Secrets { get; set; } = [];
    [Id(1)] public Dictionary<string, string> Settings { get; set; } = new(StringComparer.Ordinal);
    [Id(2)] public long Revision { get; set; }
    [Id(3)] public string[] PersonFields { get; set; } = [];
    [Id(4)] public string[] ClearedFields { get; set; } = [];
}

[GrainType("integration.registration")]
internal sealed class IntegrationNeuron(
    [PersistentState("registration", IntoChatOSNames.PlatformGrainStorage)] IPersistentState<IntegrationState> store,
    IReadOnlyList<IntegrationSchema> definitions,
    ISecretSealer sealer,
    ILogger<IntegrationNeuron> logger,
    ICallerAmbient callers,
    IConfiguration? configuration = null) : Grain, IIntegration
{
    internal const string KeyPrefix = "integration/";
    private const int MaxValueLength = 16 * 1024;
    private IntegrationSchema? _definition;

    private IntegrationSchema Definition => _definition ??= Resolve();

    public Task<IntegrationSnapshot> Read() => Task.FromResult(SnapshotOf(store.State));

    public async Task<IntegrationSnapshot> Configure(ConfigureIntegration request)
    {
        RefuseAppCalls();
        var values = Validate(request);
        var next = CopyOf(store.State);
        foreach (var (field, value) in values)
        {
            Audit("store", field);
            Write(next, field, value);
            next.PersonFields = [.. next.PersonFields.Where(owned => owned != field), field];
            next.ClearedFields = [.. next.ClearedFields.Where(cleared => cleared != field)];
        }

        return await Commit(next);
    }

    private Dictionary<string, string> Validate(ConfigureIntegration request)
    {
        ArgumentNullException.ThrowIfNull(request);
        var values = request.Values;
        if (values is null || values.Count == 0) { throw new ArgumentException("Provide at least one value."); }
        if (values.Keys.Any(field => !Definition.AllFields.Contains(field, StringComparer.Ordinal)))
        {
            throw new ArgumentException($"A submitted field is not part of this integration; it accepts: {string.Join(", ", Definition.AllFields)}.");
        }

        if (values.Values.Any(value => string.IsNullOrWhiteSpace(value) || value.Length > MaxValueLength))
        {
            throw new ArgumentException($"Every value must be non-empty and at most {MaxValueLength} characters.");
        }

        return values;
    }

    private void Write(IntegrationState state, string field, string value)
    {
        if (Definition.IsSetting(field)) { state.Settings[field] = value; }
        else { state.Secrets = [.. state.Secrets.Where(secret => secret.Key != field), new KeyValuePair<string, SealedSecret>(field, sealer.Seal(field, value))]; }
    }

    private async Task<IntegrationSnapshot> Commit(IntegrationState next)
    {
        next.Revision++;
        var snapshot = SnapshotOf(next);
        var previous = store.State;
        store.State = next;
        try { await store.WriteStateAsync(); }
        catch { store.State = previous; throw; }
        return snapshot;
    }

    public async Task<IntegrationSnapshot> Clear(string field)
    {
        RefuseAppCalls();
        if (field is null || !Definition.AllFields.Contains(field, StringComparer.Ordinal))
        {
            throw new ArgumentException($"The field is not part of this integration; it accepts: {string.Join(", ", Definition.AllFields)}.");
        }

        if (!Has(store.State, field)) { return SnapshotOf(store.State); }
        Audit("remove", field);
        var next = CopyOf(store.State);
        next.Secrets = [.. next.Secrets.Where(secret => secret.Key != field)];
        next.Settings.Remove(field);
        next.PersonFields = [.. next.PersonFields.Where(owned => owned != field)];
        next.ClearedFields = [.. next.ClearedFields.Where(cleared => cleared != field), field];
        return await Commit(next);
    }

    public Task<ReleasedIntegration> Release()
    {
        if (!CallerRules.IsKernel(callers.Current))
        {
            throw new InvalidOperationException("Only trusted platform code can release a registration.");
        }

        var snapshot = SnapshotOf(store.State);
        if (snapshot.Status != IntegrationStatus.Ready) { throw new InvalidOperationException("The registration is not fully configured."); }

        return Task.FromResult(new ReleasedIntegration { Values = CollectReleasedValues(), Snapshot = snapshot });
    }

    private Dictionary<string, string> CollectReleasedValues()
    {
        var values = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var field in Definition.AllFields)
        {
            if (!store.State.ClearedFields.Contains(field, StringComparer.Ordinal) && ResolveConfigValue(field) is { Length: > 0 } configured)
            {
                values[field] = configured;
            }
        }

        foreach (var (name, setting) in store.State.Settings) { values[name] = setting; }
        foreach (var (name, secret) in store.State.Secrets) { values[name] = sealer.Open(secret); }
        return values;
    }

    private void RefuseAppCalls()
    {
        if (Grants.CapabilityGrantPolicy.IsAppCaller(callers.Current))
        {
            throw new UnauthorizedAccessException("Installed apps cannot use provider registrations.");
        }
    }

    private void Audit(string operation, string field)
    {
        var caller = callers.Current;
        logger.LogInformation("Registration {Operation} for {Provider}/{Field} requested by {Actor} in {Brain}.",
            operation, Definition.Id, field, caller?.Actor.ToString() ?? "nobody", caller?.Brain.Value ?? "-");
    }

    private static bool Has(IntegrationState state, string field)
        => state.Settings.ContainsKey(field) || state.Secrets.Any(secret => secret.Key == field);

    private static IntegrationState CopyOf(IntegrationState state) => new()
    {
        Secrets = [.. state.Secrets],
        Settings = new(state.Settings, StringComparer.Ordinal),
        Revision = state.Revision,
        PersonFields = [.. state.PersonFields],
        ClearedFields = [.. state.ClearedFields],
    };

    private bool HasEffective(IntegrationState state, string field)
        => Has(state, field) || (!state.ClearedFields.Contains(field, StringComparer.Ordinal) && ResolveConfigValue(field) is { Length: > 0 });

    private string? ResolveConfigValue(string field)
    {
        if (configuration is null) { return null; }
        var configured = configuration[Definition.Key(field)];
        if (!string.IsNullOrWhiteSpace(configured)) { return configured; }

        return (Definition.Id, field) switch
        {
            ("google-oauth", "ClientId") => configuration["IntoChatOS:Auth:Google:ClientId"],
            ("google-oauth", "ClientSecret") => configuration["IntoChatOS:Auth:Google:ClientSecret"],
            _ => null,
        };
    }

    private IntegrationSnapshot SnapshotOf(IntegrationState state)
    {
        var missing = Definition.RequiredFields.Where(field => !HasEffective(state, field)).ToArray();
        var mergedSettings = BuildMergedSettings(state);
        var hasAny = Definition.AllFields.Any(field => HasEffective(state, field));
        var status = missing.Length == 0 ? IntegrationStatus.Ready : !hasAny ? IntegrationStatus.Unconfigured : IntegrationStatus.Partial;
        return new IntegrationSnapshot { IntegrationId = Definition.Id, Status = status, MissingFields = missing, Settings = mergedSettings, Revision = state.Revision };
    }

    private Dictionary<string, string> BuildMergedSettings(IntegrationState state)
    {
        var mergedSettings = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var field in Definition.AllFields)
        {
            if (Definition.IsSetting(field) && !state.ClearedFields.Contains(field, StringComparer.Ordinal) && ResolveConfigValue(field) is { Length: > 0 } configured)
            {
                mergedSettings[field] = configured;
            }
        }

        foreach (var (name, setting) in state.Settings) { mergedSettings[name] = setting; }
        return mergedSettings;
    }

    private IntegrationSchema Resolve()
    {
        var key = this.GetPrimaryKeyString();
        if (key.StartsWith(KeyPrefix, StringComparison.Ordinal))
        {
            var id = key[KeyPrefix.Length..];
            if (_definition is null && definitions.FirstOrDefault(definition => definition.Id == id) is { } found) { return found; }
        }

        throw new InvalidOperationException("No composed module declares this integration.");
    }
}
