using System.Text;
using IntoChat.Host.Execution;
using Microsoft.Extensions.AI;

namespace IntoChat.Modules.AI.Models.Cli;

internal static class CliSpecs
{
    internal const int MaxInlinePromptChars = 8_000;
    private static readonly TimeSpan DefaultTimeout = TimeSpan.FromSeconds(300);
    private static readonly string[] StrippedCertVars = ["SSL_CERT_FILE", "SSL_CERT_DIR", "NODE_EXTRA_CA_CERTS"];

    internal static ICliSpec Claude { get; } = new ClaudeCliSpec();
    internal static ICliSpec Codex { get; } = new CodexCliSpec();
    internal static ICliSpec Antigravity { get; } = new AntigravityCliSpec();

    internal static HostProcessRequest CreateProcessRequest(string exe, string[] args, string? workDir, string? stdin) => new(exe, args)
    {
        WorkingDirectory = string.IsNullOrWhiteSpace(workDir) ? null : workDir.Trim(),
        Timeout = DefaultTimeout,
        KillWithParent = true,
        StandardInput = stdin,
        RemoveVariables = StrippedCertVars,
    };

    internal static long? ReadLong(JsonElement root, string name)
        => root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.Number && prop.TryGetInt64(out var val) ? val : null;

    internal static string? ReadString(JsonElement root, string name)
        => root.ValueKind == JsonValueKind.Object && root.TryGetProperty(name, out var prop) && prop.ValueKind == JsonValueKind.String ? prop.GetString() : null;

    private sealed class ClaudeCliSpec : ICliSpec
    {
        public string ProviderName => "ClaudeCli";
        public string BinaryName => "claude";
        public string DefaultModelId => "claude-sonnet-4-6";

        public HostProcessRequest BuildRequest(string executable, string prompt, string model, string? effort, string? workingDirectory, string? sessionId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
            var useStdin = prompt.Length > MaxInlinePromptChars;
            var args = useStdin ? new List<string>(8) { "-p", "--output-format", "json" } : new List<string>(8) { "-p", prompt, "--output-format", "json" };
            if (!string.IsNullOrWhiteSpace(model) && !IsPlaceholder(model)) { args.AddRange(["--model", model.Trim()]); }
            if (!string.IsNullOrWhiteSpace(effort)) { args.AddRange(["--effort", effort.Trim()]); }
            if (!string.IsNullOrWhiteSpace(sessionId)) { args.AddRange(["--resume", sessionId.Trim()]); }
            return CreateProcessRequest(executable, [.. args], workingDirectory, useStdin ? prompt : null);
        }

        public CliReply ParseOutput(HostProcessResult raw)
        {
            ArgumentNullException.ThrowIfNull(raw);
            if (raw.ExitCode != 0) { throw new InvalidOperationException(string.IsNullOrWhiteSpace(raw.Detail) ? "Claude CLI exited with an error." : raw.Detail); }
            var trimmed = raw.Output.Trim();
            if (!TryExtractJson(trimmed, out var json)) { return new CliReply(trimmed, null, null); }
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;
            if (root.TryGetProperty("is_error", out var err) && err.ValueKind == JsonValueKind.True)
            {
                throw new InvalidOperationException(ReadString(root, "result") ?? ReadString(root, "error") ?? trimmed);
            }
            var text = ReadString(root, "result") ?? ReadString(root, "response") ?? ReadString(root, "text") ?? ReadString(root, "content") ?? trimmed;
            var sessionId = ReadString(root, "session_id") ?? ReadString(root, "sessionId") ?? ReadString(root, "conversation_id");
            return new CliReply(text, sessionId, ReadUsage(root));
        }

        private static bool IsPlaceholder(string model)
            => string.Equals(model.Trim(), "claude-cli", StringComparison.OrdinalIgnoreCase)
                || string.Equals(model.Trim(), "default", StringComparison.OrdinalIgnoreCase);

        private static bool TryExtractJson(string text, out string json)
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
            var input = (ReadLong(u, "input_tokens") ?? 0) + (ReadLong(u, "cache_read_input_tokens") ?? 0) + (ReadLong(u, "cache_creation_input_tokens") ?? 0);
            var output = ReadLong(u, "output_tokens") ?? 0;
            var total = ReadLong(u, "total_tokens") ?? (input + output);
            return input == 0 && output == 0 && total == 0 ? null : new UsageDetails { InputTokenCount = input, OutputTokenCount = output, TotalTokenCount = total };
        }
    }

    private sealed class CodexCliSpec : ICliSpec
    {
        public string ProviderName => "CodexCli";
        public string BinaryName => "codex";
        public string DefaultModelId => "codex-cli";

        public HostProcessRequest BuildRequest(string executable, string prompt, string model, string? effort, string? workingDirectory, string? sessionId)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(prompt);
            var useStdin = prompt.Length > MaxInlinePromptChars;
            var args = new List<string>(10) { "exec" };
            if (!string.IsNullOrWhiteSpace(sessionId)) { args.Add("resume"); }
            args.Add("--json");
            if (!string.IsNullOrWhiteSpace(model) && !IsPlaceholder(model)) { args.AddRange(["--model", model.Trim()]); }
            if (!string.IsNullOrWhiteSpace(workingDirectory) && string.IsNullOrWhiteSpace(sessionId)) { args.AddRange(["--cd", workingDirectory.Trim()]); }
            if (!string.IsNullOrWhiteSpace(sessionId)) { args.Add(sessionId.Trim()); }
            args.Add(useStdin ? "-" : prompt);
            var request = CreateProcessRequest(executable, [.. args], workingDirectory, useStdin ? prompt : null);
            return string.IsNullOrWhiteSpace(effort) ? request : request with { Environment = new Dictionary<string, string> { ["CODEX_REASONING_EFFORT"] = effort.Trim() } };
        }

        public CliReply ParseOutput(HostProcessResult raw)
        {
            ArgumentNullException.ThrowIfNull(raw);
            if (raw.ExitCode != 0) { throw new InvalidOperationException(string.IsNullOrWhiteSpace(raw.Detail) ? "Codex CLI exited with an error." : raw.Detail); }
            var trimmed = raw.Output.Trim();
            return string.IsNullOrEmpty(trimmed) ? new CliReply(string.Empty, null, null) : ParseJsonLines(trimmed);
        }

        private static CliReply ParseJsonLines(string trimmed)
        {
            string? threadId = null;
            UsageDetails? usage = null;
            var messages = new StringBuilder();
            var anyJson = false;
            foreach (var rawLine in trimmed.Split('\n'))
            {
                var line = rawLine.Trim();
                if (line.StartsWith('{') && TryConsumeLine(line, ref threadId, ref usage, messages)) { anyJson = true; }
            }
            return anyJson ? new CliReply(messages.Length > 0 ? messages.ToString().Trim() : trimmed, threadId, usage) : new CliReply(trimmed, null, null);
        }

        private static bool TryConsumeLine(string line, ref string? threadId, ref UsageDetails? usage, StringBuilder messages)
        {
            try
            {
                using var doc = JsonDocument.Parse(line);
                var root = doc.RootElement;
                if (root.ValueKind != JsonValueKind.Object) { return false; }
                threadId ??= ReadString(root, "thread_id") ?? ReadString(root, "threadId") ?? ReadString(root, "session_id");
                usage ??= ReadUsage(root);
                AppendText(root, messages);
                return true;
            }
            catch (JsonException) { return false; }
        }

        private static void AppendText(JsonElement root, StringBuilder messages)
        {
            var text = root.TryGetProperty("item", out var item) && item.ValueKind == JsonValueKind.Object
                && string.Equals(ReadString(item, "type"), "agent_message", StringComparison.OrdinalIgnoreCase)
                    ? ReadString(item, "text")
                    : ReadString(root, "result") ?? ReadString(root, "response") ?? ReadString(root, "message") ?? ReadString(root, "text");
            if (string.IsNullOrWhiteSpace(text)) { return; }
            if (messages.Length > 0) { _ = messages.AppendLine(); }
            _ = messages.Append(text);
        }

        private static bool IsPlaceholder(string model)
            => string.Equals(model.Trim(), "codex-cli", StringComparison.OrdinalIgnoreCase)
                || string.Equals(model.Trim(), "default", StringComparison.OrdinalIgnoreCase);

        private static UsageDetails? ReadUsage(JsonElement root)
        {
            if (!root.TryGetProperty("usage", out var u) || u.ValueKind != JsonValueKind.Object) { return null; }
            var input = (ReadLong(u, "input_tokens") ?? 0) + (ReadLong(u, "cached_input_tokens") ?? 0);
            var output = ReadLong(u, "output_tokens") ?? 0;
            var total = ReadLong(u, "total_tokens") ?? (input + output);
            return input == 0 && output == 0 && total == 0 ? null : new UsageDetails { InputTokenCount = input, OutputTokenCount = output, TotalTokenCount = total };
        }
    }
}
