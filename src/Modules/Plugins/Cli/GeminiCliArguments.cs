using System.Collections.Frozen;

namespace IntoChat.OS.Modules.Cli;

internal static class GeminiCliArguments
{
    public const string BinaryName = "gemini";

    private static readonly FrozenSet<string> AllowedSubcommands = new[]
    {
        "mcp",
        "extensions",
        "skills",
        "hooks",
        "gemma",
        "models",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private static readonly FrozenSet<string> AllowedApprovalModes = new[]
    {
        "default",
        "auto_edit",
        "yolo",
        "plan",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    public static string[] BuildPrompt(GeminiPromptRequest request)
    {
        ArgumentNullException.ThrowIfNull(request);
        ArgumentException.ThrowIfNullOrWhiteSpace(request.Prompt);

        var args = new List<string> { "-p", request.Prompt, "-o", "json" };
        AppendOptionalFlag(args, "-m", request.Model);
        if (!string.IsNullOrWhiteSpace(request.ApprovalMode))
        {
            var mode = request.ApprovalMode.Trim();
            if (!AllowedApprovalModes.Contains(mode))
            {
                throw new ArgumentException($"Unsupported Gemini approval mode '{mode}'.", nameof(request));
            }
            AppendOptionalFlag(args, "--approval-mode", mode);
        }

        AppendOptionalFlag(args, "--resume", request.ResumeSession);
        if (request.Sandbox) { args.Add("--sandbox"); }
        return [.. args];
    }

    private static void AppendOptionalFlag(List<string> args, string flag, string? value)
    {
        if (string.IsNullOrWhiteSpace(value)) { return; }
        args.Add(flag);
        args.Add(value.Trim());
    }

    public static string[] BuildListModels() => ["--list-models"];

    public static string[] BuildListSessions() => ["--list-sessions"];

    public static string[] BuildDeleteSession(string sessionIndex)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sessionIndex);
        return ["--delete-session", sessionIndex.Trim()];
    }

    public static string[] BuildSubcommand(string subcommand, string[]? arguments)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(subcommand);
        var normalized = subcommand.Trim();
        if (!AllowedSubcommands.Contains(normalized))
        {
            throw new ArgumentException($"Unsupported Gemini CLI subcommand '{normalized}'.", nameof(subcommand));
        }

        if (arguments is null or { Length: 0 })
        {
            return [normalized];
        }

        var args = new string[arguments.Length + 1];
        args[0] = normalized;
        for (var i = 0; i < arguments.Length; i++)
        {
            args[i + 1] = arguments[i] ?? throw new ArgumentException("Subcommand arguments cannot contain null entries.", nameof(arguments));
        }

        return args;
    }
}
