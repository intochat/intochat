using System.Collections.Immutable;
using DigitalBrain;
using DigitalBrain.Neurons;
using Microsoft.Extensions.Logging;

namespace IntoChat.OS.Modules.Apps.Scripts;

[GenerateSerializer, Alias("scripts.hosted-record")]
internal sealed record HostedScriptRecord(
    [property: Id(0)] string Name,
    [property: Id(1)] string Title,
    [property: Id(2)] string Summary,
    [property: Id(3)] string EntryScript,
    [property: Id(4)] string Version,
    [property: Id(5)] string[] AllowedContracts,
    [property: Id(6)] string[] SubscribedSignals,
    [property: Id(7)] string ScriptSource,
    [property: Id(8)] HostedScriptStatus Status,
    [property: Id(9)] DateTimeOffset? StartedAt = null,
    [property: Id(10)] string? LastError = null)
{
    public SkillManifest ToManifest() => new(
        Name,
        Title,
        Summary,
        EntryScript,
        AllowedContracts ?? [],
        SubscribedSignals ?? [],
        string.IsNullOrWhiteSpace(Version) ? "1.0.0" : Version);

    public HostedScriptView ToView(LiveHostedScriptState? live = null)
    {
        var status = live?.Status ?? Status;
        var startedAt = live is not null ? live.StartedAt : StartedAt;
        var lastError = live?.LastError ?? LastError;
        return new HostedScriptView(
            Name,
            Title,
            Summary,
            string.IsNullOrWhiteSpace(Version) ? "1.0.0" : Version,
            AllowedContracts ?? [],
            SubscribedSignals ?? [],
            status,
            startedAt,
            lastError);
    }
}

[GenerateSerializer, Alias("scripts.host-state")]
internal sealed record ScriptHostState(
    [property: Id(0)] ImmutableDictionary<string, HostedScriptRecord> Scripts)
{
    public ScriptHostState() : this(ImmutableDictionary<string, HostedScriptRecord>.Empty.WithComparers(StringComparer.Ordinal)) { }
}

/// <summary>
/// Durable Orleans neuron backing <see cref="IScriptHost"/>: compiles, persists, starts, stops, and lists
/// sandboxed named C# script skills for a brain.
/// </summary>
[Neuron("workspace.scripts")]
internal sealed class ScriptHostNeuron(
    HostedScriptCompiler compiler,
    HostedScriptRuntime runtime,
    ILogger<ScriptHostNeuron>? logger = null) : Neuron<ScriptHostState>, IScriptHost
{
    private readonly Dictionary<string, byte[]> _compiledAssemblies = new(StringComparer.Ordinal);

    public async Task<HostedScriptView> DeployAsync(
        SkillManifest manifest,
        string scriptSource,
        bool autoStart = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentException.ThrowIfNullOrWhiteSpace(manifest.Name);
        var name = manifest.Name.Trim();
        var allowedContracts = HostedScriptRuntime.NormalizeAndValidateAllowedContracts(manifest.AllowedContracts);
        var subscribedSignals = (manifest.SubscribedSignals ?? [])
            .Where(static s => !string.IsNullOrWhiteSpace(s))
            .Select(static s => s.Trim())
            .Distinct(StringComparer.Ordinal)
            .ToArray();

        await runtime.StopAsync(Id.Brain, name, cancellationToken).ConfigureAwait(true);

        var compiled = compiler.Compile(name, scriptSource ?? string.Empty);
        if (!compiled.Succeeded)
        {
            _compiledAssemblies.Remove(name);
            var errorMessage = string.Join("; ", compiled.Errors);
            var faulted = new HostedScriptRecord(
                Name: name,
                Title: string.IsNullOrWhiteSpace(manifest.Title) ? name : manifest.Title.Trim(),
                Summary: manifest.Summary?.Trim() ?? string.Empty,
                EntryScript: string.IsNullOrWhiteSpace(manifest.EntryScript) ? $"{name}.cs" : manifest.EntryScript.Trim(),
                Version: string.IsNullOrWhiteSpace(manifest.Version) ? "1.0.0" : manifest.Version.Trim(),
                AllowedContracts: allowedContracts,
                SubscribedSignals: subscribedSignals,
                ScriptSource: scriptSource ?? string.Empty,
                Status: HostedScriptStatus.Faulted,
                StartedAt: null,
                LastError: errorMessage);

            await Save(State with { Scripts = State.Scripts.SetItem(name, faulted) }, new HostedScriptsChanged(name, HostedScriptStatus.Faulted)).ConfigureAwait(true);
            return faulted.ToView();
        }

        _compiledAssemblies[name] = compiled.AssemblyBytes;
        var deployed = new HostedScriptRecord(
            Name: name,
            Title: string.IsNullOrWhiteSpace(manifest.Title) ? name : manifest.Title.Trim(),
            Summary: manifest.Summary?.Trim() ?? string.Empty,
            EntryScript: string.IsNullOrWhiteSpace(manifest.EntryScript) ? $"{name}.cs" : manifest.EntryScript.Trim(),
            Version: string.IsNullOrWhiteSpace(manifest.Version) ? "1.0.0" : manifest.Version.Trim(),
            AllowedContracts: allowedContracts,
            SubscribedSignals: subscribedSignals,
            ScriptSource: scriptSource ?? string.Empty,
            Status: HostedScriptStatus.Deployed,
            StartedAt: null,
            LastError: null);

        await Save(State with { Scripts = State.Scripts.SetItem(name, deployed) }, new HostedScriptsChanged(name, HostedScriptStatus.Deployed)).ConfigureAwait(true);

        return autoStart
            ? await StartAsync(name, cancellationToken).ConfigureAwait(true)
            : deployed.ToView();
    }

    public async Task<HostedScriptView> StartAsync(string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var key = name.Trim();
        if (!State.Scripts.TryGetValue(key, out var record))
        {
            throw new KeyNotFoundException($"Hosted script '{key}' is not deployed.");
        }

        if (!_compiledAssemblies.TryGetValue(key, out var assemblyBytes))
        {
            var recompiled = compiler.Compile(key, record.ScriptSource);
            if (!recompiled.Succeeded)
            {
                var failed = record with
                {
                    Status = HostedScriptStatus.Faulted,
                    StartedAt = null,
                    LastError = string.Join("; ", recompiled.Errors),
                };
                await Save(State with { Scripts = State.Scripts.SetItem(key, failed) }, new HostedScriptsChanged(key, HostedScriptStatus.Faulted)).ConfigureAwait(true);
                return failed.ToView();
            }

            assemblyBytes = recompiled.AssemblyBytes;
            _compiledAssemblies[key] = assemblyBytes;
        }

        try
        {
            var startedAt = await runtime.StartAsync(
                Id.Brain,
                record.ToManifest(),
                assemblyBytes,
                Context.Caller,
                cancellationToken).ConfigureAwait(true);

            var running = record with
            {
                Status = HostedScriptStatus.Running,
                StartedAt = startedAt,
                LastError = null,
            };
            await Save(State with { Scripts = State.Scripts.SetItem(key, running) }, new HostedScriptsChanged(key, HostedScriptStatus.Running)).ConfigureAwait(true);
            return running.ToView();
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            logger?.LogWarning(ex, "Failed to start hosted script {BrainId}/{ScriptName}.", Id.Brain.Value, key);
            var faulted = record with
            {
                Status = HostedScriptStatus.Faulted,
                StartedAt = null,
                LastError = ex.Message,
            };
            await Save(State with { Scripts = State.Scripts.SetItem(key, faulted) }, new HostedScriptsChanged(key, HostedScriptStatus.Faulted)).ConfigureAwait(true);
            return faulted.ToView();
        }
    }

    public async Task<HostedScriptView> StopAsync(string name, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var key = name.Trim();
        if (!State.Scripts.TryGetValue(key, out var record))
        {
            throw new KeyNotFoundException($"Hosted script '{key}' is not deployed.");
        }

        await runtime.StopAsync(Id.Brain, key, cancellationToken).ConfigureAwait(true);

        var stopped = record with
        {
            Status = HostedScriptStatus.Stopped,
            StartedAt = null,
        };
        await Save(State with { Scripts = State.Scripts.SetItem(key, stopped) }, new HostedScriptsChanged(key, HostedScriptStatus.Stopped)).ConfigureAwait(true);
        return stopped.ToView();
    }

    public Task<HostedScriptView[]> ListAsync(CancellationToken cancellationToken = default)
    {
        var views = State.Scripts.Values
            .OrderBy(static r => r.Name, StringComparer.Ordinal)
            .Select(r => r.ToView(runtime.TryGetLiveState(Id.Brain, r.Name)))
            .ToArray();
        return Task.FromResult(views);
    }
}
