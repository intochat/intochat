using IntoChat.OS.Host.Visuals;

namespace IntoChat.OS.Tests.Unit.Framework.Visuals;

public sealed class VisualCatalogFacts
{
    private static readonly string[] ExpectedFrozenIconKeys =
    [
        // Brands
        "brand:aspire",
        "brand:github",
        "brand:gmail",
        "brand:salesforce",
        "brand:intochat",
        "brand:docker",
        "brand:dotnet",
        "brand:bitcoin",
        // Providers
        "provider:anthropic",
        "provider:openai",
        "provider:google",
        "provider:ollama",
        "provider:qwen",
        "provider:xai",
        "provider:openrouter",
        "provider:foundry",
        "provider:foundrylocal",
        "provider:openaicompatible",
        "provider:sherpaonnx",
        "provider:llamacpp",
        // Capabilities
        "capability:memory",
        "capability:codegraph",
        "capability:traces",
        "capability:http",
        "capability:notifications",
        "capability:shield",
        "capability:files",
        "capability:studio",
        // ArtCraft Studios (17)
        "artcraft:artcraft",
        "artcraft:photocraft",
        "artcraft:filmcraft",
        "artcraft:vectorcraft",
        "artcraft:lightcraft",
        "artcraft:effectcraft",
        "artcraft:designcraft",
        "artcraft:pdfcraft",
        "artcraft:wordcraft",
        "artcraft:soundcraft",
        "artcraft:deckcraft",
        "artcraft:cadcraft",
        "artcraft:gridcraft",
        "artcraft:figcraft",
        "artcraft:texturecraft",
        "artcraft:materialcraft",
        "artcraft:solidcraft",
    ];

    [Fact]
    public void FrozenIconVocabularyMatchesTheCanonicalKeys()
    {
        Assert.Equal(45, ExpectedFrozenIconKeys.Length);
        Assert.Equal(
            ExpectedFrozenIconKeys.OrderBy(static k => k, StringComparer.Ordinal),
            VisualCatalog.AllIconKeys.OrderBy(static k => k, StringComparer.Ordinal));
    }

    [Fact]
    public void ForContractAndProviderResolveCanonicalVocabularyBrandsStudiosAndProviders()
    {
        (string Key, string Label, string Icon, string Accent, string Category)[] contracts =
        [
            ("IAspire", "Aspire", "brand:aspire", "#512BD4", "Developer"),
            ("aspire", "Aspire", "brand:aspire", "#512BD4", "Developer"),
            ("IGitHub", "GitHub", "brand:github", "#24292F", "Developer"),
            ("IGmail", "Gmail", "brand:gmail", "#EA4335", "Connector"),
            ("ISalesforce", "Salesforce", "brand:salesforce", "#00A1E0", "Connector"),
            ("IMemory", "Memory", "capability:memory", "#8B5CF6", "Intelligence"),
            ("ICodeGraph", "CodeGraph", "capability:codegraph", "#10B981", "Developer"),
            ("studio", "Ino Studio", "brand:intochat", "#6366F1", "Studio"),
            ("ITraceReader", "System Traces", "capability:traces", "#F59E0B", "Diagnostics"),
            ("IHttpRead", "Web HTTPS", "capability:http", "#0EA5E9", "Network"),
            ("INotifications", "Notifications", "capability:notifications", "#EC4899", "System"),
            ("IConfirmations", "Human Approval", "capability:shield", "#F97316", "Security"),
            ("IArtCraftStudio", "ArtCraft", "artcraft:artcraft", "#6366F1", "ArtCraft Studio"),
        ];
        foreach (var (key, label, icon, accent, category) in contracts)
        {
            var visual = VisualCatalog.ForContract(key);
            Assert.Equal(new VisualDescriptor(label, icon, accent, category), visual);
            Assert.Contains(visual.IconKey, (IReadOnlySet<string>)VisualCatalog.AllIconKeys);
        }

        (string Id, string Label, string Icon, string Accent)[] studios =
        [
            ("artcraft", "ArtCraft", "artcraft:artcraft", "#6366F1"),
            ("photocraft", "PhotoCraft", "artcraft:photocraft", "#06B6D4"),
            ("filmcraft", "FilmCraft", "artcraft:filmcraft", "#8B5CF6"),
            ("vectorcraft", "VectorCraft", "artcraft:vectorcraft", "#F59E0B"),
            ("lightcraft", "LightCraft", "artcraft:lightcraft", "#38BDF8"),
            ("effectcraft", "EffectCraft", "artcraft:effectcraft", "#A855F7"),
            ("designcraft", "DesignCraft", "artcraft:designcraft", "#EC4899"),
            ("pdfcraft", "PdfCraft", "artcraft:pdfcraft", "#EF4444"),
            ("wordcraft", "WordCraft", "artcraft:wordcraft", "#2563EB"),
            ("soundcraft", "SoundCraft", "artcraft:soundcraft", "#10B981"),
            ("deckcraft", "DeckCraft", "artcraft:deckcraft", "#F97316"),
            ("cadcraft", "CADCraft", "artcraft:cadcraft", "#0EA5E9"),
            ("gridcraft", "GridCraft", "artcraft:gridcraft", "#16A34A"),
            ("figcraft", "FigCraft", "artcraft:figcraft", "#F43F5E"),
            ("texturecraft", "TextureCraft", "artcraft:texturecraft", "#D97706"),
            ("materialcraft", "MaterialCraft", "artcraft:materialcraft", "#EA580C"),
            ("solidcraft", "SolidCraft", "artcraft:solidcraft", "#14B8A6"),
        ];
        foreach (var (id, label, icon, accent) in studios)
        {
            Assert.Equal(new VisualDescriptor(label, icon, accent, "ArtCraft Studio"), VisualCatalog.ForContract(id));
            Assert.Equal(icon, VisualCatalog.ForContract($"owner/artcraft/{id}.ExecuteCommand").IconKey);
        }

        (string Provider, string Label, string Icon, string Accent)[] providers =
        [
            ("anthropic", "Anthropic", "provider:anthropic", "#D97757"),
            ("openai", "OpenAI", "provider:openai", "#10A37F"),
            ("google", "Google", "provider:google", "#4285F4"),
            ("ollama", "Ollama (Local GPU)", "provider:ollama", "#6366F1"),
            ("xai", "xAI", "provider:xai", "#18181B"),
            ("openrouter", "OpenRouter", "provider:openrouter", "#6467F2"),
            ("foundry", "Foundry Local", "provider:foundry", "#0078D4"),
            ("provider:foundrylocal", "Foundry Local", "provider:foundry", "#0078D4"),
            ("openaicompatible", "OpenAI-Compatible", "provider:openaicompatible", "#10A37F"),
            ("sherpaonnx", "sherpa-onnx", "provider:sherpaonnx", "#10A37F"),
        ];
        foreach (var (provider, label, icon, accent) in providers)
        {
            var visual = VisualCatalog.ForProvider(provider);
            Assert.Equal(new VisualDescriptor(label, icon, accent, label), visual);
            Assert.Contains(visual.IconKey, (IReadOnlySet<string>)VisualCatalog.AllIconKeys);
        }
    }

    [Fact]
    public void VisualCatalogHasNoModelLookup()
        => Assert.Null(typeof(VisualCatalog).GetMethod("ForModel"));
}
