using System.Text;
using IntoChat.Host.Execution;
using Microsoft.Extensions.AI;

namespace IntoChat.Modules.AI.Models.Cli;

internal sealed class AntigravityCliSpec : ICliSpec
{
    public string ProviderName => "Antigravity";
    public string BinaryName => "agy";
    public string DefaultModelId => "gemini-4-neon-low";

    public HostProcessRequest BuildRequest(string executable, string prompt, string model, string? effort, string? workingDirectory, string? sessionId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
        var useStdin = prompt.Length > CliSpecs.MaxInlinePromptChars;
        var args = useStdin
            ? new List<string>(12) { "--input-format", "stream-json", "--output-format", "stream-json", "-p", string.Empty, "--disable-slash-commands" }
            : new List<string>(10) { "-p", prompt, "--output-format", "json" };
        var normalizedModel = NormalizeModel(model, effort);
        if (!string.IsNullOrWhiteSpace(normalizedModel)) { args.AddRange(["--model", normalizedModel]); }
        if (!string.IsNullOrWhiteSpace(effort)) { args.AddRange(["--effort", effort.Trim()]); }
        if (!string.IsNullOrWhiteSpace(sessionId)) { args.AddRange(["--conversation", sessionId.Trim()]); }
        return CliSpecs.CreateProcessRequest(executable, [.. args], workingDirectory, useStdin ? BuildStreamInputLine(prompt) : null);
    }

    public CliReply ParseOutput(HostProcessResult raw)
    {
        ArgumentNullException.ThrowIfNull(raw);
        if (raw.ExitCode != 0) { throw new InvalidOperationException(string.IsNullOrWhiteSpace(raw.Detail) ? "Antigravity CLI exited with an error." : raw.Detail); }
        var trimmed = raw.Output.Trim();
        if (TryExtractStreamResult(trimmed, out var streamObj)) { return ParseJson(streamObj, trimmed); }
        if (TryExtractJsonObject(trimmed, out var json)) { return ParseJson(json, trimmed); }
        return new CliReply(trimmed, null, null);
    }

    private static CliReply ParseJson(string json, string fallback)
    {
        using var doc = JsonDocument.Parse(json);
        var root = doc.RootElement;
        if (root.TryGetProperty("result", out var nested) && nested.ValueKind == JsonValueKind.Object) { root = nested; }
        var text = CliSpecs.ReadString(root, "result") ?? CliSpecs.ReadString(root, "response") ?? CliSpecs.ReadString(root, "text") ?? CliSpecs.ReadString(root, "content") ?? fallback;
        var cid = CliSpecs.ReadString(root, "conversation_id") ?? CliSpecs.ReadString(root, "conversationId") ?? CliSpecs.ReadString(root, "session_id") ?? CliSpecs.ReadString(root, "sessionId");
        return new CliReply(text, cid, ReadUsage(root));
    }

    private static string? NormalizeModel(string? model, string? effort)
    {
        if (string.IsNullOrWhiteSpace(model)) { return null; }
        var trimmed = model.Trim();
        var tier = effort?.Trim().ToLowerInvariant() is "low" or "medium" or "high" or "xhigh" ? effort.Trim().ToLowerInvariant() : "low";
        return trimmed.ToLowerInvariant() switch
        {
            "neon" or "gemini-neon" => $"gemini-4-neon-{tier}",
            "carbon" or "gemini-carbon" => $"gemini-4-carbon-{(tier == "xhigh" ? "high" : tier)}",
            "helium" or "gemini-helium" => $"gemini-helium-{tier}",
            _ => trimmed,
        };
    }

    private static string BuildStreamInputLine(string prompt)
    {
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("event", "user");
            w.WriteStartObject("message");
            w.WriteString("role", "user");
            w.WriteString("content", prompt);
            w.WriteEndObject();
            w.WriteEndObject();
        }
        return Encoding.UTF8.GetString(ms.ToArray()) + "\n";
    }

    private static bool TryExtractStreamResult(string text, out string json)
    {
        json = string.Empty;
        if (!text.Contains("\"event\":\"result\"", StringComparison.Ordinal)) { return false; }
        foreach (var line in text.Split('\n').Reverse())
        {
            var clean = line.Trim();
            if (clean.StartsWith('{') && clean.Contains("\"event\":\"result\"", StringComparison.Ordinal)) { json = clean; return true; }
        }
        return false;
    }

    private static bool TryExtractJsonObject(string text, out string json)
    {
        json = string.Empty;
        var start = text.IndexOf('{');
        var end = text.LastIndexOf('}');
        if (start < 0 || end <= start) { return false; }
        var candidate = text[start..(end + 1)];
        try { using var _ = JsonDocument.Parse(candidate); json = candidate; return true; }
        catch (JsonException) { return false; }
    }

    private static UsageDetails? ReadUsage(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("usage", out var u) || u.ValueKind != JsonValueKind.Object) { return null; }
        var input = CliSpecs.ReadLong(u, "input_tokens") ?? CliSpecs.ReadLong(u, "prompt_tokens") ?? 0;
        var output = CliSpecs.ReadLong(u, "output_tokens") ?? CliSpecs.ReadLong(u, "completion_tokens") ?? 0;
        var total = CliSpecs.ReadLong(u, "total_tokens") ?? (input + output);
        return input == 0 && output == 0 && total == 0 ? null : new UsageDetails { InputTokenCount = input, OutputTokenCount = output, TotalTokenCount = total };
    }
}
