using System.Text.RegularExpressions;

namespace IntoChat.Aspire;

// The one redactor for everything Aspire hands an agent: resource URLs, console lines, command replies, structured logs and
// traces. The AppHost's bridge mapping calls it before a value reaches the socket, and AspireNeuron calls it again on every
// IAspire output, so an older AppHost cannot leak through either. A resource URL loses its fragment, because a fragment
// carries a browser-only secret (#presence=).
public static partial class AspireRedaction
{
    public const string Redacted = "[redacted]";

    public static string? Text(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return value;
        }
        var text = UrlCredsRegex().Replace(value, "$1[REDACTED]@");
        text = TokenRegex().Replace(text, "[REDACTED]");
        text = KvSecretRegex().Replace(text, "$1$2[REDACTED]");
        text = PresenceAssignmentRegex().Replace(text, "$1=" + Redacted);
        return PresenceHeaderRegex().Replace(text, "$1: " + Redacted);
    }

    public static string Url(string url)
    {
        ArgumentNullException.ThrowIfNull(url);
        var fragment = url.IndexOf('#', StringComparison.Ordinal);
        return Text(fragment < 0 ? url : url[..fragment]) ?? string.Empty;
    }

    public static string[] Lines(string[]? lines)
        => lines is null ? [] : [.. lines.Select(static line => Text(line) ?? string.Empty)];

    public static BridgeSnapshot Snapshot(BridgeSnapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        return snapshot with
        {
            Urls = [.. (snapshot.Urls ?? []).Select(Url).Where(static url => url.Length > 0).Distinct(StringComparer.Ordinal)],
            Commands = [.. (snapshot.Commands ?? []).Select(Command)],
        };
    }

    public static AspireCommand Command(AspireCommand command)
    {
        ArgumentNullException.ThrowIfNull(command);
        return command with
        {
            DisplayName = Text(command.DisplayName) ?? string.Empty,
            Description = Text(command.Description),
            ConfirmationMessage = Text(command.ConfirmationMessage),
        };
    }

    public static AspireResources Resources(AspireResources resources)
    {
        ArgumentNullException.ThrowIfNull(resources);
        return resources with
        {
            Items = [.. (resources.Items ?? []).Select(static item => item with
            {
                Instances = [.. (item.Instances ?? []).Select(static instance => instance with
                {
                    Urls = [.. (instance.Urls ?? []).Select(Url).Where(static url => url.Length > 0).Distinct(StringComparer.Ordinal)],
                    Commands = [.. (instance.Commands ?? []).Select(Command)],
                })],
            })],
        };
    }

    public static AspireCommandResult Result(AspireCommandResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        return result with { Message = Text(result.Message), Known = result.Known is null ? null : Lines(result.Known) };
    }

    public static BridgeCommandReply Reply(BridgeCommandReply reply)
    {
        ArgumentNullException.ThrowIfNull(reply);
        return reply with { Message = Text(reply.Message) };
    }

    public static AspireLogEntry Log(AspireLogEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        return entry with { Message = Text(entry.Message) ?? string.Empty, Exception = Text(entry.Exception) };
    }

    public static AspireTraceSpan Span(AspireTraceSpan span)
    {
        ArgumentNullException.ThrowIfNull(span);
        return span with { Name = Text(span.Name) ?? string.Empty, Error = Text(span.Error) };
    }

    [GeneratedRegex(@"(https?://)[^/\s:@""']+:[^/\s@""']+@", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UrlCredsRegex();

    [GeneratedRegex(@"(?:Bearer\s+[A-Za-z0-9._\-/+]+=*|sk-(?:proj-|ant-(?:api\d{2}-)?)?[A-Za-z0-9_\-]{8,}|github_pat_[A-Za-z0-9_]{12,}|gh[pousr]_[A-Za-z0-9_]{8,}|AIza[0-9A-Za-z_\-]{20,}|xox[baprs]-[0-9A-Za-z\-]{10,}|vault://[A-Za-z0-9._\-/:]+)", RegexOptions.CultureInvariant)]
    private static partial Regex TokenRegex();

    [GeneratedRegex(@"(?i)\b(password|pwd|client_secret|access_token|refresh_token|api_key|apikey)\s*([=:])\s*([^\s;,""'\}]+)", RegexOptions.CultureInvariant)]
    private static partial Regex KvSecretRegex();

    // presence=<token> (a URL fragment or query) and INTOCHAT_PRESENCE_TOKEN=<token> (a dart-define or an environment line).
    [GeneratedRegex(@"(?i)\b(presence|INTOCHAT_PRESENCE_TOKEN)=(?!\[redacted\])[^\s&#;,""'\]\}\)]+", RegexOptions.CultureInvariant)]
    private static partial Regex PresenceAssignmentRegex();

    [GeneratedRegex(@"(?i)\b(X-IntoChat-Presence|X-Presence-Token)\s*:\s*(?!\[redacted\])[^\s;,""']+", RegexOptions.CultureInvariant)]
    private static partial Regex PresenceHeaderRegex();
}
