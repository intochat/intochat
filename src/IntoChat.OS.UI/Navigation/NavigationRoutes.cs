namespace IntoChat.OS.UI;

public sealed record BrowserNavArgs(
    string? Section = null,
    string? TraceId = null,
    string? GrainFilter = null,
    string? Route = null,
    string? BaseUrl = null) : IScreenRoute<BrowserNavArgs>
{
    public static BrowserNavArgs FromInput(string input)
        => (input.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || input.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
            && Uri.TryCreate(input, UriKind.Absolute, out var uri)
            && string.IsNullOrEmpty(uri.AbsolutePath.Trim('/'))
            && string.IsNullOrEmpty(uri.Fragment)
            ? new BrowserNavArgs(BaseUrl: input)
            : new BrowserNavArgs(Route: input);
}

public sealed record StudioNavArgs(
    string? TargetId = null,
    string? Lens = null,
    string? FlowId = null,
    string? CandidateId = null,
    string? FilePath = null,
    string? Mode = null) : IScreenRoute<StudioNavArgs>
{
    public static StudioNavArgs FromInput(string input)
    {
        if (IsCandidateToken(input)) { return new StudioNavArgs(CandidateId: input); }
        if (IsStudioLensKeyword(input)) { return new StudioNavArgs(Lens: input, Mode: input); }
        return IsExplicitStudioTarget(input) ? new StudioNavArgs(TargetId: input) : new StudioNavArgs(TargetId: input, FlowId: input);
    }

    private static bool IsCandidateToken(string candidate)
    {
        if (candidate.Length is < 2 or > 5 || candidate[0] is not ('w' or 'W')) { return false; }
        for (var i = 1; i < candidate.Length; i++) { if (!char.IsAsciiDigit(candidate[i])) { return false; } }
        return true;
    }

    private static bool IsStudioLensKeyword(string candidate)
        => candidate.ToLowerInvariant() is "flow" or "plan" or "code" or "changes" or "verify" or "pr" or "brain" or "state" or "source" or "signals";

    private static bool IsExplicitStudioTarget(string candidate)
        => candidate.StartsWith("trace/", StringComparison.OrdinalIgnoreCase)
            || candidate.StartsWith("trace:", StringComparison.OrdinalIgnoreCase)
            || candidate.StartsWith("node:", StringComparison.OrdinalIgnoreCase)
            || candidate.StartsWith("unit:", StringComparison.OrdinalIgnoreCase)
            || candidate.StartsWith("pulse:", StringComparison.OrdinalIgnoreCase)
            || candidate.StartsWith("edge:", StringComparison.OrdinalIgnoreCase)
            || candidate.StartsWith("app.", StringComparison.OrdinalIgnoreCase);
}

public sealed record TasksNavArgs(
    string? FlowId = null,
    string? Tab = null,
    string? ConfirmationId = null,
    string? DraftPreviewId = null) : IScreenRoute<TasksNavArgs>
{
    public static TasksNavArgs FromInput(string input)
    {
        var lower = input.ToLowerInvariant();
        if (lower is "board" or "kanban" or "table" or "list" or "approvals" or "confirmations")
        {
            var tab = lower switch { "kanban" => "board", "list" => "table", "confirmations" => "approvals", _ => lower };
            return new TasksNavArgs(Tab: tab);
        }
        if (input.StartsWith("confirm:", StringComparison.OrdinalIgnoreCase)
            || input.StartsWith("confirmation:", StringComparison.OrdinalIgnoreCase))
        {
            var id = input[(input.IndexOf(':', StringComparison.Ordinal) + 1)..].Trim();
            return new TasksNavArgs(Tab: "approvals", ConfirmationId: id.Length > 0 ? id : null);
        }
        if (input.StartsWith("draft:", StringComparison.OrdinalIgnoreCase))
        {
            var id = input["draft:".Length..].Trim();
            return new TasksNavArgs(Tab: "approvals", DraftPreviewId: id.Length > 0 ? id : null);
        }
        return new TasksNavArgs(FlowId: input);
    }
}

public sealed record InoNavArgs(
    string? Prompt = null,
    string? ConversationId = null,
    string? FocusTarget = null) : IScreenRoute<InoNavArgs>
{
    public static InoNavArgs FromInput(string input)
    {
        if (input.StartsWith("conversation:", StringComparison.OrdinalIgnoreCase)
            || input.StartsWith("chat:", StringComparison.OrdinalIgnoreCase))
        {
            var id = input[(input.IndexOf(':', StringComparison.Ordinal) + 1)..].Trim();
            return new InoNavArgs(ConversationId: id.Length > 0 ? id : null);
        }
        if (input.StartsWith("focus:", StringComparison.OrdinalIgnoreCase)
            || input.StartsWith("node:", StringComparison.OrdinalIgnoreCase))
        {
            return new InoNavArgs(FocusTarget: input);
        }
        return new InoNavArgs(Prompt: input);
    }
}

public sealed record SettingsNavArgs(
    string? Section = null,
    string? SubPage = null,
    string? Sheet = null,
    string? SearchQuery = null) : IScreenRoute<SettingsNavArgs>
{
    public static SettingsNavArgs FromInput(string input)
    {
        if (!input.Contains('/', StringComparison.Ordinal)) { return new SettingsNavArgs(Section: input); }
        var parts = input.Split('/', 2, StringSplitOptions.TrimEntries);
        return new SettingsNavArgs(
            Section: parts.Length > 0 && parts[0].Length > 0 ? parts[0] : null,
            SubPage: parts.Length > 1 && parts[1].Length > 0 ? parts[1] : null);
    }
}
