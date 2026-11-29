using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using DigitalBrain.Capabilities.Connections.Integrations;
using DigitalBrain.Capabilities.Storage.Confinement;
using DigitalBrain.Modules.Configuration;
using IntoChat.OS.Host.Configuration;
using IntoChat.OS.Host.Execution;
using IntoChat.OS.Modules.Identity.Contracts.Accounts;
using Microsoft.Extensions.Configuration;

namespace IntoChat.Aspire.Candidates;

// The candidate's git worktree under the aspire Integration's Workdir: written from the proposal (Prepare), gated by
// building what it changed (BuildGate), promoted by moving the live ref (Commit, Uncommit) and removed when it ends.
// Every runtime boots what this prepared; the statics name, check and configure a candidate for them.
internal sealed partial class CandidateWorkspace
{
    // Promotion advances this ref, never a branch someone has checked out; people fast-forward their branch from it.
    public const string LiveRef = "refs/intochat-os/live";

    internal const string OtlpHttpEndpoint = IntoChat.Aspire.CandidateEnvironment.OtlpHttpEndpoint;
    internal const string AspNetCoreEnvironmentKey = "ASPNETCORE_ENVIRONMENT";
    internal const string OtlpExporterEndpointKey = "OTEL_EXPORTER_OTLP_ENDPOINT";
    internal const string OtlpExporterProtocolKey = "OTEL_EXPORTER_OTLP_PROTOCOL";
    internal static readonly string[] ExportCadence = ["OTEL_BSP_SCHEDULE_DELAY", "OTEL_BLRP_SCHEDULE_DELAY", "OTEL_METRIC_EXPORT_INTERVAL"];

    private static readonly string[] CopiedSections =
    [
        ModuleConfiguration.ModulesSectionName + ":",
        IdentityHostOptions.SectionName + ":",
    ];

    private static readonly string[] AmbientSecretExactNames =
    [
        "HOME",
        "USERPROFILE",
        "SSH_AUTH_SOCK",
        "SSH_AGENT_PID",
        "GIT_ASKPASS",
        "GIT_CONFIG_GLOBAL",
        "GH_TOKEN",
        "GITHUB_TOKEN",
        "NUGET_API_KEY",
        "DOCKER_AUTH_CONFIG",
    ];

    private static readonly string[] AmbientSecretPrefixes =
    [
        "AWS_",
        "AZURE_",
        "GITHUB_",
        "SSH_",
    ];

    private readonly IProcessRunner _processes;
    private readonly Func<CancellationToken, Task<string>> _workdir;

    public CandidateWorkspace(IModuleIntegrations<AspireModule> integrations, IProcessRunner processes)
        : this(processes, ct => Workdir(integrations, ct))
    {
    }

    internal CandidateWorkspace(IProcessRunner processes, Func<CancellationToken, Task<string>> workdir)
    {
        _processes = processes ?? throw new ArgumentNullException(nameof(processes));
        _workdir = workdir ?? throw new ArgumentNullException(nameof(workdir));
    }

    public async Task<PreparedCandidate> Prepare(
        string baseSha,
        string summary,
        IReadOnlyDictionary<string, string> files,
        CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(files);
        var root = await _workdir(ct).ConfigureAwait(false);
        var git = Git(root);
        var staging = Path.Combine(root, "worktrees", $"staging-{Guid.NewGuid():N}");
        var added = false;
        try
        {
            await git.AddWorktree(staging, baseSha, ct).ConfigureAwait(false);
            added = true;
            foreach (var (path, content) in files)
            {
                string target;
                try
                {
                    target = PathConfinement.ResolveUnder(staging, path, refuseLinks: true);
                }
                catch (ConfinementDenied)
                {
                    throw new CandidateHostException("prepare", $"{path} leaves the worktree");
                }

                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                await File.WriteAllTextAsync(target, content, ct).ConfigureAwait(false);
            }

            await git.Stage(staging, ct).ConfigureAwait(false);
            await git.Commit(staging, summary, ct).ConfigureAwait(false);
            var sha = await git.ShortSha(staging, ct).ConfigureAwait(false);
            var worktree = WorktreeOf(root, sha);
            await git.MoveWorktree(staging, worktree, ct).ConfigureAwait(false);
            return new PreparedCandidate(sha, worktree);
        }
        catch (Exception error)
        {
            if (added)
            {
                await git.RemoveWorktree(staging, CancellationToken.None).ConfigureAwait(false);
            }

            if (error is CandidateHostException or OperationCanceledException)
            {
                throw;
            }

            throw new CandidateHostException("prepare", error.Message);
        }
    }

    public async Task<string?> Commit(string sha, CancellationToken ct)
    {
        Checked(sha);
        try
        {
            var root = await _workdir(ct).ConfigureAwait(false);
            return await Git(root).Advance(LiveRef, sha, ct).ConfigureAwait(false);
        }
        catch (InvalidOperationException error)
        {
            throw new CandidateHostException("commit", error.Message);
        }
    }

    public async Task Uncommit(string sha, string? previous, CancellationToken ct)
    {
        Checked(sha);
        try
        {
            var root = await _workdir(ct).ConfigureAwait(false);
            await Git(root).Retreat(LiveRef, sha, previous, ct).ConfigureAwait(false);
        }
        catch (InvalidOperationException error)
        {
            throw new CandidateHostException("commit", error.Message);
        }
    }

    // One rule for every runtime: build each project a file of the candidate's commit belongs to, then run the test
    // projects in the tests folder beside each such project's folder.
    public async Task BuildGate(string sha, CancellationToken ct)
    {
        Checked(sha);
        var root = await _workdir(ct).ConfigureAwait(false);
        var worktree = WorktreeOf(root, sha);
        string[] changed;
        try
        {
            changed = await Git(root).ChangedFiles(worktree, "HEAD~1", ct).ConfigureAwait(false);
        }
        catch (InvalidOperationException error)
        {
            throw new CandidateHostException("gate", error.Message);
        }

        var projects = changed
            .Select(file => ProjectOf(worktree, file))
            .OfType<string>()
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        foreach (var project in projects)
        {
            await Dotnet(_processes, "gate", worktree, ct, "build", project).ConfigureAwait(false);
        }

        var tests = projects
            .Select(project => Path.Combine(Path.GetDirectoryName(Path.GetDirectoryName(project)!)!, "tests"))
            .Where(Directory.Exists)
            .SelectMany(folder => Directory.GetDirectories(folder).Where(dir => Directory.EnumerateFiles(dir, "*.csproj").Any()))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();
        foreach (var test in tests)
        {
            await Dotnet(_processes, "gate", worktree, ct, "test", "--project", test).ConfigureAwait(false);
        }
    }

    // The worktree Prepare wrote; a candidate that ends takes it with it (its commit stays in the repository).
    public async Task Remove(string sha, CancellationToken ct)
    {
        Checked(sha);
        var root = await _workdir(ct).ConfigureAwait(false);
        var worktree = WorktreeOf(root, sha);
        if (Directory.Exists(worktree))
        {
            await Git(root).RemoveWorktree(worktree, ct).ConfigureAwait(false);
        }
    }

    public static async Task<string> Dotnet(IProcessRunner processes, string stage, string worktree, CancellationToken ct, params string[] args)
    {
        ArgumentNullException.ThrowIfNull(processes);
        var result = await processes.RunAsync("dotnet", args, worktree, null, ct).ConfigureAwait(false);
        if (result.ExitCode != 0)
        {
            throw new CandidateHostException(stage, $"dotnet {string.Join(' ', args)}:\n{Tail(result)}");
        }

        return result.Output;
    }

    public static async Task<string> Workdir(IModuleIntegrations<AspireModule> integrations, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(integrations);
        var snapshot = await integrations.Get("aspire").ReadAsync(ct).ConfigureAwait(false);
        return snapshot.Settings.TryGetValue(AspireModule.WorkdirField, out var workdir) && workdir is { Length: > 0 }
            ? Path.GetFullPath(workdir)
            : throw new CandidateHostException("prepare", "the aspire Integration has no Workdir");
    }

    // The aspire Integration's two secrets, projected by AspireModuleHosting from the live resource's environment.
    public static async Task<CandidateSecrets> Secrets(IModuleIntegrations<AspireModule> integrations, CancellationToken ct)
    {
        ArgumentNullException.ThrowIfNull(integrations);
        var released = await integrations.Get("aspire").ReleaseAsync(ct).ConfigureAwait(false);
        var model = released.Values.TryGetValue(AspireModule.CandidateModelField, out var json) && json is { Length: > 0 }
            ? JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? []
            : [];
        return new CandidateSecrets(model);
    }

    public static string WorktreeOf(string root, string sha) => Path.Combine(root, "worktrees", sha);

    public static string Secret() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    public static string Tail(HostProcessResult result, int lines = 40)
    {
        ArgumentNullException.ThrowIfNull(result);
        var all = (result.Output + "\n" + result.Error).Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return string.Join('\n', all.TakeLast(lines));
    }

    public static void Checked(string sha)
    {
        if (sha is null || !Sha().IsMatch(sha))
        {
            throw new CandidateHostException("sha", $"'{sha}' is not a commit sha");
        }
    }

    public static Dictionary<string, string> CopySafeHostConfiguration(
        IConfiguration live,
        bool rewriteLoopbackForContainer = false)
    {
        ArgumentNullException.ThrowIfNull(live);
        var environment = live.AsEnumerable()
            .Where(pair => pair.Value is not null && Travels(pair.Key))
            .ToDictionary(pair => ModuleConfiguration.EnvironmentName(pair.Key), pair => pair.Value!, StringComparer.Ordinal);
        environment["ASPNETCORE_ENVIRONMENT"] = live["ASPNETCORE_ENVIRONMENT"] ?? "Development";
        environment["DOTNET_ENVIRONMENT"] = live["DOTNET_ENVIRONMENT"] ?? live["ASPNETCORE_ENVIRONMENT"] ?? "Development";
        environment[Env(AuthKeys.Posture)] = "Open";
        if (rewriteLoopbackForContainer)
        {
            environment[Env(AuthKeys.AllowOpenOnNetwork)] = "true";
        }

        if (live[OtlpHttpEndpoint] is { Length: > 0 } otlpHttp)
        {
            environment["OTEL_EXPORTER_OTLP_ENDPOINT"] = rewriteLoopbackForContainer ? FromContainer(otlpHttp) : otlpHttp;
            environment["OTEL_EXPORTER_OTLP_PROTOCOL"] = "http/protobuf";
        }
        else if (live["OTEL_EXPORTER_OTLP_ENDPOINT"] is { Length: > 0 } otlp)
        {
            environment["OTEL_EXPORTER_OTLP_ENDPOINT"] = rewriteLoopbackForContainer ? FromContainer(otlp) : otlp;
            if (live["OTEL_EXPORTER_OTLP_PROTOCOL"] is { Length: > 0 } protocol)
            {
                environment["OTEL_EXPORTER_OTLP_PROTOCOL"] = protocol;
            }
        }

        if (live["OTEL_EXPORTER_OTLP_HEADERS"] is { Length: > 0 } headers)
        {
            environment["OTEL_EXPORTER_OTLP_HEADERS"] = headers;
        }

        foreach (var cadence in ExportCadence)
        {
            if (live[cadence] is { Length: > 0 } value)
            {
                environment[cadence] = value;
            }
        }

        ScrubAmbientHostSecrets(environment);
        return environment;
    }

    public static void ScrubAmbientHostSecrets(Dictionary<string, string> environment)
    {
        ArgumentNullException.ThrowIfNull(environment);
        ChildEnvironmentPolicy.ScrubCustodyAndSecretVariables(environment);
        var toRemove = environment.Keys
            .Where(key =>
                AmbientSecretExactNames.Any(exact => string.Equals(key, exact, StringComparison.OrdinalIgnoreCase))
                || AmbientSecretPrefixes.Any(prefix => key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            .ToArray();
        foreach (var key in toRemove)
        {
            environment.Remove(key);
        }
    }

    internal static string Env(string key) => ModuleConfiguration.EnvironmentName(key);

    internal static string IntegrationVariable(string id, string field)
        => ModuleConfiguration.IntegrationEnvironmentName(id, field);

    private Git Git(string root) => new(_processes, Path.GetDirectoryName(Path.GetFullPath(root))!);

    private static string? ProjectOf(string worktree, string file)
    {
        var full = Path.GetFullPath(worktree);
        for (var dir = Path.GetDirectoryName(Path.GetFullPath(Path.Combine(full, file))); dir is not null && dir.Length > full.Length; dir = Path.GetDirectoryName(dir))
        {
            if (Directory.Exists(dir) && Directory.EnumerateFiles(dir, "*.csproj").FirstOrDefault() is { } project)
            {
                return project;
            }
        }

        return null;
    }

    private static bool Travels(string key)
        => CopiedSections.Any(section => key.StartsWith(section, StringComparison.OrdinalIgnoreCase));

    private static string FromContainer(string url)
        => url.Replace("localhost", "host.docker.internal", StringComparison.OrdinalIgnoreCase)
            .Replace("127.0.0.1", "host.docker.internal", StringComparison.Ordinal);

    [GeneratedRegex("^[0-9a-f]{7,40}$", RegexOptions.CultureInvariant)]
    private static partial Regex Sha();
}

internal sealed record CandidateSecrets(IReadOnlyDictionary<string, string> Model);
