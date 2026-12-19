namespace IntoChat.OS.LocalSetup;

public enum LauncherKind { Default, Headless, ConfigFile, Local, Preflight, Reset, Unknown }

public sealed record LauncherCommand(
    LauncherKind Kind,
    string? ProfileWord,
    IReadOnlyList<string> Remaining,
    bool SkipPreflight = false,
    bool Json = false,
    string? Fake = null,
    bool Pull = false,
    bool NoFail = false,
    string? Model = null,
    string? Endpoint = null,
    bool AllowRegistry = false,
    string? Error = null)
{
    public const int UsageExitCode = 2;
    public int? ImmediateExitCode => Kind == LauncherKind.Unknown ? UsageExitCode : null;

    public LocalModelOptions ModelOptions => new()
    {
        Model = Model ?? LocalModelOptions.DefaultModel,
        Endpoint = Endpoint ?? LocalModelOptions.DefaultEndpoint,
        EndpointExplicit = Endpoint is not null,
        AllowRegistry = AllowRegistry,
    };

    public static LauncherCommand Parse(string[] args)
    {
        ArgumentNullException.ThrowIfNull(args);
        var (kind, word, index) = ParseKind(args);
        var command = new LauncherCommand(kind, word, []);
        return kind == LauncherKind.Unknown
            ? command with { Error = $"Unknown profile '{word}'. Use default, headless, local, preflight, reset or a .json config file." }
            : ParseFlags(args, index, command);
    }

    public IReadOnlyList<string> ProfileArguments() => Kind switch
    {
        LauncherKind.Headless => [LocalSetupKeys.Argument(LocalSetupKeys.ShellEnabled, "false")],
        LauncherKind.ConfigFile => [LocalSetupKeys.Argument(LocalSetupKeys.ConfigFile, Path.GetFullPath(ProfileWord!))],
        _ => [],
    };

    public IReadOnlyList<string> LocalAppHostArguments(bool shellAvailable)
    {
        var arguments = new List<string> { LocalSetupKeys.Argument(LocalSetupKeys.Topology, LocalSetupKeys.LocalTopology) };
        if (!shellAvailable) { arguments.Add(LocalSetupKeys.Argument(LocalSetupKeys.ShellEnabled, "false")); }
        if (Model is not null) { arguments.Add(LocalSetupKeys.Argument(LocalSetupKeys.ModelOverride, Model)); }
        arguments.AddRange(Remaining);
        return arguments;
    }

    public IReadOnlyList<string> AppHostArguments() => [.. ProfileArguments(), .. Remaining];

    private static (LauncherKind Kind, string? Word, int Index) ParseKind(string[] args)
    {
        if (args.Length == 0 || args[0].StartsWith('-')) { return (LauncherKind.Default, null, 0); }
        var word = args[0];
        var kind = word switch
        {
            "default" => LauncherKind.Default,
            "headless" => LauncherKind.Headless,
            "local" => LauncherKind.Local,
            "preflight" => LauncherKind.Preflight,
            "reset" => LauncherKind.Reset,
            _ when word.EndsWith(".json", StringComparison.OrdinalIgnoreCase) => LauncherKind.ConfigFile,
            _ => LauncherKind.Unknown,
        };
        return (kind, word, 1);
    }

    private static LauncherCommand ParseFlags(string[] args, int index, LauncherCommand command)
    {
        var remaining = new List<string>();
        for (; index < args.Length; index++)
        {
            var arg = args[index];
            if (arg == "--") { remaining.AddRange(args.Skip(index + 1)); break; }
            if (arg is "--fake" or "--model" or "--endpoint")
            {
                if (index + 1 >= args.Length || args[index + 1].StartsWith('-')) { return command with { Kind = LauncherKind.Unknown, Error = $"{arg} needs a value." }; }
                command = ApplyValueFlag(command, arg, args[++index]);
                continue;
            }

            command = ApplySwitchFlag(command, arg, remaining);
        }

        return command with { Remaining = remaining };
    }

    private static LauncherCommand ApplyValueFlag(LauncherCommand command, string flag, string value) => flag switch
    {
        "--fake" => command with { Fake = value },
        "--model" => command with { Model = value },
        _ => command with { Endpoint = value },
    };

    private static LauncherCommand ApplySwitchFlag(LauncherCommand command, string arg, List<string> remaining)
    {
        switch (arg)
        {
            case "--skip-preflight": return command with { SkipPreflight = true };
            case "--json": return command with { Json = true };
            case "--pull": return command with { Pull = true };
            case "--no-fail": return command with { NoFail = true };
            case "--allow-registry": return command with { AllowRegistry = true };
            default: remaining.Add(arg); return command;
        }
    }
}
