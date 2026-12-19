using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using IntoChat.OS.Release;

namespace IntoChat.OS.LocalSetup.Checks;

public sealed class DiskCheck : IPreflightCheck
{
    public const long WarnBelowBytes = 20L * 1024 * 1024 * 1024;
    public const long FailBelowBytes = 10L * 1024 * 1024 * 1024;

    public Task<IReadOnlyList<CheckResult>> RunAsync(PreflightContext context, CancellationToken cancellationToken)
    {
        var env = context.Environment;
        var models = env.Env("OLLAMA_MODELS");
        if (string.IsNullOrWhiteSpace(models))
        {
            var home = env.Env(env.IsWindows ? "USERPROFILE" : "HOME");
            models = string.IsNullOrWhiteSpace(home) ? context.Options.RepositoryRoot : Path.Combine(home, ".ollama", "models");
        }

        return Task.FromResult<IReadOnlyList<CheckResult>>(
        [
            Evaluate("disk-repo", "the repository drive", env.FreeBytes(context.Options.RepositoryRoot)),
            Evaluate("disk-models", "the Ollama models drive", env.FreeBytes(models)),
        ]);
    }

    private static CheckResult Evaluate(string id, string where, long? free)
    {
        const string fix = "Free disk space; local setup needs about 20 GiB for container images and the model.";
        return free switch
        {
            null => CheckResult.Warn(id, $"Could not read free space on {where}.", fix),
            < FailBelowBytes => CheckResult.Fail(id, $"Only {SizeText.Gibibytes(free.Value)} free on {where}; at least 10 GiB is required.", fix),
            < WarnBelowBytes => CheckResult.Warn(id, $"{SizeText.Gibibytes(free.Value)} free on {where}; 20 GiB is recommended.", fix),
            _ => CheckResult.Pass(id, $"{SizeText.Gibibytes(free.Value)} free on {where}."),
        };
    }
}

public sealed class DockerEngineCheck : IPreflightCheck
{
    public const string Id = "docker-engine";

    public async Task<IReadOnlyList<CheckResult>> RunAsync(PreflightContext context, CancellationToken cancellationToken)
        => [await context.DockerInfoAsync(cancellationToken).ConfigureAwait(false) is { } info
            ? CheckResult.Pass(Id, $"Docker is running ({info.Cpus} CPUs).")
            : CheckResult.Fail(Id, "Docker is not running or not installed.", "Start Docker Desktop (install from https://www.docker.com/products/docker-desktop if missing).")];
}

public sealed class LinuxContainersCheck : IPreflightCheck
{
    public const string Id = "linux-containers";

    public async Task<IReadOnlyList<CheckResult>> RunAsync(PreflightContext context, CancellationToken cancellationToken)
        => await context.DockerInfoAsync(cancellationToken).ConfigureAwait(false) is not { } info
            ? []
            : [info.OsType == "linux"
                ? CheckResult.Pass(Id, "Docker runs Linux containers.")
                : CheckResult.Fail(Id, $"Docker runs {info.OsType} containers.", "Switch Docker Desktop to Linux containers.")];
}

public sealed class DockerMemoryCheck : IPreflightCheck
{
    public const string Id = "docker-memory";
    public const long WarnBelowBytes = 6L * 1024 * 1024 * 1024;
    public const long FailBelowBytes = 3L * 1024 * 1024 * 1024;

    public async Task<IReadOnlyList<CheckResult>> RunAsync(PreflightContext context, CancellationToken cancellationToken)
    {
        if (await context.DockerInfoAsync(cancellationToken).ConfigureAwait(false) is not { } info) { return []; }
        var text = SizeText.Gibibytes(info.MemTotalBytes);
        const string fix = "Give Docker Desktop at least 6 GiB (Settings > Resources, or memory= in .wslconfig).";
        return [info.MemTotalBytes < FailBelowBytes ? CheckResult.Fail(Id, $"Docker VM has {text} memory; at least 3 GiB is required.", fix)
            : info.MemTotalBytes < WarnBelowBytes ? CheckResult.Warn(Id, $"Docker VM has {text} memory; 6 GiB is recommended.", fix)
            : CheckResult.Pass(Id, $"Docker VM has {text} memory.")];
    }
}

public sealed partial class PortsCheck : IPreflightCheck
{
    public const string Id = "ports";
    public static readonly IReadOnlyList<int> FixedPorts = [15100, 17197, 21123, 21124, 21125, 22146];
    private static readonly IReadOnlyList<int> ShellPorts = [54721, 54722, 54723];

    [GeneratedRegex(@"^\s*(\d+)\s+(\d+)\s*\*?\s*$", RegexOptions.CultureInvariant | RegexOptions.Multiline)]
    private static partial Regex Range();

    public async Task<IReadOnlyList<CheckResult>> RunAsync(PreflightContext context, CancellationToken cancellationToken)
    {
        var excluded = await GetExcludedRangesAsync(context, cancellationToken).ConfigureAwait(false);
        IReadOnlyList<int> ports = context.Options.ShellEnabled ? [context.UiPort, .. FixedPorts, .. ShellPorts] : [context.UiPort, .. FixedPorts];
        var results = new List<CheckResult>();
        foreach (var port in ports)
        {
            if (excluded.Any(r => port >= r.Start && port <= r.End)) { results.Add(CheckResult.Fail($"port-{port}", $"port {port} is excluded by Windows.", $"Release the reserved range (netsh int ipv4 show excludedportrange protocol=tcp) or reboot; port {port} is fixed.")); }
            else if (!context.Environment.CanBind(port)) { results.Add(CheckResult.Fail($"port-{port}", $"port {port} is in use.", $"Stop the process using port {port} (netstat -ano | findstr :{port}).")); }
        }

        return results.Count == 0 ? [CheckResult.Pass(Id, $"{ports.Count} fixed ports are free.")] : results;
    }

    private static async Task<List<(int Start, int End)>> GetExcludedRangesAsync(PreflightContext context, CancellationToken ct)
    {
        var excluded = new List<(int Start, int End)>();
        if (!context.Environment.IsWindows) { return excluded; }
        var netsh = await context.Environment.RunAsync("netsh", ["int", "ipv4", "show", "excludedportrange", "protocol=tcp"], ct).ConfigureAwait(false);
        if (netsh.ExitCode != 0) { return excluded; }
        foreach (Match m in Range().Matches(netsh.StdoutText))
        {
            excluded.Add((int.Parse(m.Groups[1].Value, CultureInfo.InvariantCulture), int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)));
        }

        return excluded;
    }
}

public sealed class OllamaCheck : IPreflightCheck
{
    public const string Id = "ollama";
    public const string InstallUrl = "https://ollama.com/download";

    public async Task<IReadOnlyList<CheckResult>> RunAsync(PreflightContext context, CancellationToken cancellationToken)
        => [await context.GetAsync(new Uri(context.Options.Model.EndpointUri, "/api/version"), cancellationToken).ConfigureAwait(false) is null
            ? CheckResult.Fail(Id, "Ollama is not reachable.", $"Install Ollama from {InstallUrl} and start it.")
            : CheckResult.Pass(Id, "Ollama is running.")];
}

public sealed class ModelPresentCheck : IPreflightCheck
{
    public const string Id = "model";

    public async Task<IReadOnlyList<CheckResult>> RunAsync(PreflightContext context, CancellationToken cancellationToken)
    {
        var model = context.Options.Model.Model;
        if (await context.GetAsync(new Uri(context.Options.Model.EndpointUri, "/api/tags"), cancellationToken).ConfigureAwait(false) is not { } body) { return []; }
        return [Contains(body, model)
            ? CheckResult.Pass(Id, $"Model {model} is installed.")
            : CheckResult.Warn(Id, $"Model {model} is not installed; it will be pulled.", $"Run 'ollama pull {model}' or start with --pull (the download is several GB).")];
    }

    public static bool Contains(string tagsJson, string model)
    {
        var wanted = model.Contains(':', StringComparison.Ordinal) ? model : model + ":latest";
        try
        {
            var tags = JsonSerializer.Deserialize(tagsJson, ReleaseJsonContext.Default.OllamaTagsResponse);
            return tags?.Models?.Any(m => string.Equals(m.Name, wanted, StringComparison.OrdinalIgnoreCase)) == true;
        }
        catch (JsonException) { return false; }
    }
}

public sealed class GpuCheck : IPreflightCheck
{
    public const string Id = "gpu";
    private static readonly string[] NvidiaSmiArgs = ["--query-gpu=name,memory.total", "--format=csv,noheader,nounits"];

    public async Task<IReadOnlyList<CheckResult>> RunAsync(PreflightContext context, CancellationToken cancellationToken)
    {
        var result = await context.Environment.RunAsync("nvidia-smi", NvidiaSmiArgs, cancellationToken).ConfigureAwait(false);
        var first = result.ExitCode == 0 ? ParseFirstGpu(result.StdoutText) : null;
        return [first is null
            ? CheckResult.Warn(Id, "No NVIDIA GPU detected; CPU mode, expect slow answers.", "Install a current NVIDIA driver, or accept CPU mode (qwen3.5:2b is faster: --model qwen3.5:2b).")
            : CheckResult.Pass(Id, $"NVIDIA GPU: {first}.")];
    }

    private static string? ParseFirstGpu(string output)
    {
        var line = output.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).FirstOrDefault();
        if (string.IsNullOrWhiteSpace(line)) { return null; }
        var comma = line.LastIndexOf(',');
        var name = (comma >= 0 ? line[..comma] : line).Trim();
        if (name.Length == 0) { return null; }
        if (comma < 0) { return name; }
        var mem = line[(comma + 1)..].Trim();
        if (mem.EndsWith("MiB", StringComparison.OrdinalIgnoreCase)) { mem = mem[..^3].TrimEnd(); }
        return long.TryParse(mem, NumberStyles.Integer, CultureInfo.InvariantCulture, out var mib) && mib > 0 ? $"{name}, {mib} MiB" : name;
    }
}

public sealed class DotnetSdkCheck : IPreflightCheck
{
    public const string Id = "dotnet-sdk";

    public async Task<IReadOnlyList<CheckResult>> RunAsync(PreflightContext context, CancellationToken cancellationToken)
    {
        var result = await context.Environment.RunAsync("dotnet", ["--version"], cancellationToken).ConfigureAwait(false);
        var version = result.ExitCode == 0 ? result.StdoutText.Trim() : null;
        return [string.IsNullOrEmpty(version)
            ? CheckResult.Fail(Id, ".NET SDK was not found.", "Install the .NET SDK version in global.json from https://dotnet.microsoft.com/download.")
            : CheckResult.Pass(Id, $".NET SDK {version}.")];
    }
}

public sealed class FlutterCheck : IPreflightCheck
{
    public const string Id = "flutter";

    public async Task<IReadOnlyList<CheckResult>> RunAsync(PreflightContext context, CancellationToken cancellationToken)
    {
        var result = await context.Environment.RunAsync("flutter", ["--version"], cancellationToken).ConfigureAwait(false);
        return [result.ExitCode == 0
            ? CheckResult.Pass(Id, "Flutter SDK found.")
            : CheckResult.Warn(Id, "Flutter SDK not found (optional); the desktop shell will be skipped.", "Install Flutter for the shell, or use headless chat via the API.")];
    }
}

public sealed class WslCheck : IPreflightCheck
{
    public const string Id = "wsl";

    public async Task<IReadOnlyList<CheckResult>> RunAsync(PreflightContext context, CancellationToken cancellationToken)
    {
        if (!context.Environment.IsWindows) { return []; }
        var result = await context.Environment.RunAsync("wsl", ["-l", "-v"], cancellationToken).ConfigureAwait(false);
        if (result.ExitCode != 0) { return [CheckResult.Warn(Id, "WSL is not available.", "Run 'wsl --install' unless Docker Desktop uses Hyper-V.")]; }
        var distros = ParseDistros(result.Stdout);
        return [distros.Count == 0
            ? CheckResult.Warn(Id, "WSL has no distributions.", "Run 'wsl --install' unless Docker Desktop uses Hyper-V.")
            : CheckResult.Pass(Id, "WSL distributions: " + string.Join(", ", distros) + ".")];
    }

    public static IReadOnlyList<string> ParseDistros(byte[] stdout)
    {
        var text = Encoding.Unicode.GetString(stdout).Replace("\0", string.Empty, StringComparison.Ordinal).Trim('\uFEFF');
        var distros = new List<string>();
        foreach (var line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var cols = line.Trim().TrimStart('*').Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
            if (cols.Length >= 3 && !cols[0].Equals("NAME", StringComparison.OrdinalIgnoreCase)) { distros.Add(cols[0]); }
        }

        return distros;
    }
}
