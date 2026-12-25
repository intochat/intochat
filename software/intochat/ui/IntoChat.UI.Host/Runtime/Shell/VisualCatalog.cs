using System.Collections.Frozen;
using System.Globalization;
using System.Text.RegularExpressions;

namespace IntoChat.Host.Visuals;

public readonly record struct VisualDescriptor(string Label, string IconKey, string AccentHex, string Category);

public static partial class VisualCatalog
{
    private static readonly VisualDescriptor DefaultContractVisual = new("Capability", "capability:studio", "#64748B", "System");
    private static readonly FrozenDictionary<string, VisualDescriptor> Providers = CreateProviders();
    private static readonly FrozenDictionary<string, VisualDescriptor> Contracts = CreateContracts();
    public static readonly FrozenSet<string> AllIconKeys = Contracts.Values.Select(static d => d.IconKey).ToFrozenSet(StringComparer.Ordinal);

    [GeneratedRegex(@"^(?:neuron://)?([^#]*?)(?:#.*)?$", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex UriAndHashRegex();

    [GeneratedRegex(@"(?<=[a-z0-9])(?=[A-Z])|[-_]+", RegexOptions.CultureInvariant)]
    private static partial Regex TokenSplitRegex();

    public static VisualDescriptor ForApproval(string? sourceOrSubject)
        => TryForContract(sourceOrSubject, out var found) ? found
            : !string.IsNullOrWhiteSpace(sourceOrSubject) && sourceOrSubject.Trim().StartsWith("change-", StringComparison.OrdinalIgnoreCase)
                ? ForContract("IGitHub")
                : ForContract("IConfirmations");

    public static VisualDescriptor ForContract(string? contractOrKey)
    {
        if (TryForContract(contractOrKey, out var descriptor)) { return descriptor; }
        if (string.IsNullOrWhiteSpace(contractOrKey)) { return DefaultContractVisual; }
        var fallback = HumanizeContractToken(contractOrKey);
        return string.IsNullOrWhiteSpace(fallback) ? DefaultContractVisual : DefaultContractVisual with { Label = fallback };
    }

    public static bool TryForContract(string? contractOrKey, out VisualDescriptor descriptor)
    {
        if (string.IsNullOrWhiteSpace(contractOrKey)) { descriptor = default; return false; }
        var trimmed = StripUriAndHash(contractOrKey);
        if (Contracts.TryGetValue(trimmed, out descriptor)) { return true; }
        if (trimmed.Contains('/', StringComparison.Ordinal) && TrySlashContract(trimmed, out descriptor)) { return true; }
        return trimmed.Contains('.', StringComparison.Ordinal) && TryDottedContract(trimmed, out descriptor);
    }

    public static VisualDescriptor ForProvider(string? provider)
    {
        if (string.IsNullOrWhiteSpace(provider)) { return new("AI Model", "brand:intochat", "#6366F1", "IntoChat OS"); }
        var trimmed = provider.Trim();
        return Providers.TryGetValue(trimmed, out var found) ? found : new(trimmed, "brand:intochat", "#6366F1", trimmed);
    }

    private static bool TrySlashContract(string trimmed, out VisualDescriptor descriptor)
    {
        if (Contracts.TryGetValue(trimmed.Replace('/', '.'), out descriptor)) { return true; }
        var slash = trimmed.IndexOf('/', StringComparison.Ordinal);
        if (slash >= 0 && slash + 1 < trimmed.Length)
        {
            var rest = trimmed[(slash + 1)..];
            if (Contracts.TryGetValue(rest, out descriptor)
                || Contracts.TryGetValue(rest.Replace('/', '.'), out descriptor)
                || (rest.StartsWith("apps/", StringComparison.OrdinalIgnoreCase) && Contracts.TryGetValue(rest[5..], out descriptor))
                || (rest.StartsWith("artcraft/", StringComparison.OrdinalIgnoreCase) && Contracts.TryGetValue(rest[9..], out descriptor)))
            {
                return true;
            }
        }
        return Contracts.TryGetValue(trimmed[(trimmed.LastIndexOf('/') + 1)..], out descriptor);
    }

    private static bool TryDottedContract(string trimmed, out VisualDescriptor descriptor)
    {
        var segments = trimmed.Split('.', StringSplitOptions.RemoveEmptyEntries);
        for (var i = segments.Length - 1; i >= 0; i--)
        {
            var seg = segments[i];
            if (Contracts.TryGetValue(seg, out descriptor)) { return true; }
            if (seg.Contains('/', StringComparison.Ordinal) && Contracts.TryGetValue(seg[(seg.LastIndexOf('/') + 1)..], out descriptor)) { return true; }
        }
        if (segments.Length >= 2 && Contracts.TryGetValue($"{segments[^2]}.{segments[^1]}", out descriptor)) { return true; }
        descriptor = default;
        return false;
    }

    private static string StripUriAndHash(string raw)
        => UriAndHashRegex().Match(raw.Trim()).Groups[1].Value.Trim();

    private static string HumanizeContractToken(string raw)
    {
        var clean = StripUriAndHash(raw);
        if (clean.Contains('/', StringComparison.Ordinal)) { clean = clean[(clean.LastIndexOf('/') + 1)..]; }
        if (clean.Contains('.', StringComparison.Ordinal)) { clean = clean[(clean.LastIndexOf('.') + 1)..]; }
        if (clean.Length > 1 && clean[0] == 'I' && char.IsUpper(clean[1])) { clean = clean[1..]; }
        var spaced = TokenSplitRegex().Replace(clean, " ").Trim();
        return spaced.Length == 0 ? string.Empty
            : string.Create(spaced.Length, spaced, static (dst, src) => { src.CopyTo(dst); dst[0] = char.ToUpper(src[0], CultureInfo.InvariantCulture); });
    }

    private static FrozenDictionary<string, VisualDescriptor> CreateProviders()
    {
        var d = new Dictionary<string, VisualDescriptor>(StringComparer.OrdinalIgnoreCase);
        AddRows(d,
        [
            ("Anthropic", "provider:anthropic", "#D97757", "Anthropic", ["anthropic", "claude", "provider:anthropic"]),
            ("OpenAI", "provider:openai", "#10A37F", "OpenAI", ["openai", "provider:openai"]),
            ("Google", "provider:google", "#4285F4", "Google", ["google", "gemini", "provider:google"]),
            ("Ollama (Local GPU)", "provider:ollama", "#6366F1", "Ollama (Local GPU)", ["ollama", "local", "provider:ollama"]),
            ("Qwen", "provider:qwen", "#6366F1", "Qwen", ["qwen", "provider:qwen"]),
            ("xAI", "provider:xai", "#18181B", "xAI", ["xai", "grok", "provider:xai"]),
            ("OpenRouter", "provider:openrouter", "#6467F2", "OpenRouter", ["openrouter", "provider:openrouter"]),
            ("Foundry Local", "provider:foundry", "#0078D4", "Foundry Local", ["foundry", "foundrylocal", "foundry-local", "provider:foundry", "provider:foundrylocal"]),
            ("Azure AI Foundry", "provider:foundry", "#0078D4", "Azure AI Foundry", ["azurefoundry", "azure-foundry", "provider:azurefoundry", "provider:azure-foundry"]),
            ("OpenAI-Compatible", "provider:openaicompatible", "#10A37F", "OpenAI-Compatible", ["openaicompatible", "openai-compatible", "openai-compat", "provider:openaicompatible"]),
            ("sherpa-onnx", "provider:sherpaonnx", "#10A37F", "sherpa-onnx", ["sherpaonnx", "sherpa-onnx", "provider:sherpaonnx"]),
            ("llama.cpp (Local GGUF)", "provider:llamacpp", "#F59E0B", "llama.cpp (Local GGUF)", ["llamacpp", "llama-cpp", "llama.cpp", "provider:llamacpp"]),
            ("Gemini CLI", "provider:geminicli", "#4285F4", "Gemini CLI", ["geminicli", "gemini-cli", "provider:geminicli"]),
            ("Antigravity", "provider:antigravity", "#6366F1", "Antigravity", ["antigravity", "agy", "provider:antigravity"]),
            ("Claude Code CLI", "provider:claudecli", "#D97757", "Claude Code CLI", ["claudecli", "claude-cli", "provider:claudecli"]),
            ("Codex CLI", "provider:codexcli", "#10A37F", "Codex CLI", ["codexcli", "codex-cli", "provider:codexcli"]),
        ], includeLabel: false);
        return d.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    private static FrozenDictionary<string, VisualDescriptor> CreateContracts()
    {
        var d = new Dictionary<string, VisualDescriptor>(StringComparer.OrdinalIgnoreCase);
        foreach (var (k, v) in Providers) { if (k.StartsWith("provider:", StringComparison.OrdinalIgnoreCase)) { d[k] = v; d[v.Label] = v; } }
        d["provider:foundrylocal"] = d["provider:foundrylocal"] with { IconKey = "provider:foundrylocal" };
        AddCore(d);
        AddArtCraft(d);
        return d.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);
    }

    private static void AddCore(Dictionary<string, VisualDescriptor> d) => AddRows(d,
    [
        ("Aspire", "brand:aspire", "#512BD4", "Developer", ["IAspire", "aspire", "diagnostics.aspire", "diagnostics/aspire", "brand:aspire"]),
        ("GitHub", "brand:github", "#24292F", "Developer", ["IGitHub", "IWorkTree", "IGitHubRepository", "github", "worktree", "f2pr", "brand:github"]),
        ("Gmail", "brand:gmail", "#EA4335", "Connector", ["IGmail", "gmail", "google.gmail", "brand:gmail"]),
        ("Salesforce", "brand:salesforce", "#00A1E0", "Connector", ["ISalesforce", "salesforce", "brand:salesforce"]),
        ("Memory", "capability:memory", "#8B5CF6", "Intelligence", ["IMemory", "IMemoryEntry", "IPersonalMemory", "ai.memory", "ai.memory-entry", "ai.personal-memory", "memory", "capability:memory"]),
        ("Passenger IDE", "capability:codegraph", "#10B981", "Developer", ["passenger", "IMcpToolConnection", "connection/mcp/passenger", "passenger_activate_ide", "capability:codegraph"]),
        ("Ino Studio", "brand:intochat", "#6366F1", "Studio", ["studio", "ino.studio", "ino/studio", "synapse.studio", "ino", "brand:intochat"]),
        ("System Traces", "capability:traces", "#F59E0B", "Diagnostics", ["ITraceReader", "trace.reader", "traces", "capability:traces"]),
        ("Web HTTPS", "capability:http", "#0EA5E9", "Network", ["IHttpRead", "http@1", "http", "capability:http"]),
        ("Notifications", "capability:notifications", "#EC4899", "System", ["INotifications", "IBrainNotifications", "notifications", "os.notifications", "capability:notifications"]),
        ("Human Approval", "capability:shield", "#F97316", "Security", ["IConfirmations", "IApprovals", "confirmations", "os.confirmations", "approvals", "capability:shield"]),
        ("Files", "capability:files", "#3B82F6", "System", ["IFiles", "files", "capability:files"]),
        ("App Studio", "capability:studio", "#6366F1", "Studio", ["creator", "capability:studio"]),
        ("Docker", "brand:docker", "#2496ED", "Developer", ["docker", "brand:docker"]),
        (".NET", "brand:dotnet", "#512BD4", "Developer", ["dotnet", "brand:dotnet"]),
        ("Bitcoin", "brand:bitcoin", "#F7931A", "Finance", ["bitcoin", "btcalert", "btc", "brand:bitcoin"]),
        ("ArtCraft", "artcraft:artcraft", "#6366F1", "ArtCraft Studio", ["IArtCraftStudio", "artcraft", "craft", "craft-launcher", "artcraft:artcraft"]),
    ], includeLabel: true);

    private static void AddArtCraft(Dictionary<string, VisualDescriptor> d)
    {
        (string Label, string Id, string Hex)[] studios =
        [
            ("PhotoCraft", "photocraft", "#06B6D4"), ("FilmCraft", "filmcraft", "#8B5CF6"),
            ("VectorCraft", "vectorcraft", "#F59E0B"), ("LightCraft", "lightcraft", "#38BDF8"),
            ("EffectCraft", "effectcraft", "#A855F7"), ("DesignCraft", "designcraft", "#EC4899"),
            ("PdfCraft", "pdfcraft", "#EF4444"), ("WordCraft", "wordcraft", "#2563EB"),
            ("SoundCraft", "soundcraft", "#10B981"), ("DeckCraft", "deckcraft", "#F97316"),
            ("CADCraft", "cadcraft", "#0EA5E9"), ("GridCraft", "gridcraft", "#16A34A"),
            ("FigCraft", "figcraft", "#F43F5E"), ("TextureCraft", "texturecraft", "#D97706"),
            ("MaterialCraft", "materialcraft", "#EA580C"), ("SolidCraft", "solidcraft", "#14B8A6"),
        ];
        foreach (var (l, id, hex) in studios)
        {
            var v = new VisualDescriptor(l, $"artcraft:{id}", hex, "ArtCraft Studio");
            d[l] = v;
            d[id] = v;
            d[$"artcraft:{id}"] = v;
        }
        d["videocraft"] = d["filmcraft"];
    }

    private static void AddRows(Dictionary<string, VisualDescriptor> d, (string Label, string Icon, string Hex, string Cat, string[] Keys)[] rows, bool includeLabel)
    {
        foreach (var (label, icon, hex, cat, keys) in rows)
        {
            var v = new VisualDescriptor(label, icon, hex, cat);
            if (includeLabel) { d[label] = v; }
            foreach (var k in keys) { d[k] = v; }
        }
    }
}
