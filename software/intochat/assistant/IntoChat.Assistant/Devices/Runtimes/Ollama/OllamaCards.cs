using System.Globalization;
using IntoChat.Modules.AI.Models;
using OllamaSharp.Models;

namespace IntoChat.Modules.Devices.Runtimes.Ollama;

internal static class OllamaCards
{
    internal static ModelCard? FindCatalogued(string tagName)
    {
        if (string.IsNullOrWhiteSpace(tagName))
        {
            return null;
        }

        if (KnownModels.Find(tagName) is { } exact)
        {
            return exact;
        }

        const string latestSuffix = ":latest";
        return tagName.EndsWith(latestSuffix, StringComparison.OrdinalIgnoreCase)
            ? KnownModels.Find(tagName[..^latestSuffix.Length])
            : null;
    }

    internal static ModelCard FromTag(Model tag, ShowModelResponse? show)
    {
        ArgumentNullException.ThrowIfNull(tag);

        var bytes = tag.Size > 0 ? tag.Size : (long?)null;
        if (FindCatalogued(tag.Name) is { } catalogued)
        {
            return bytes is not null ? catalogued with { Bytes = bytes } : catalogued;
        }

        var details = show?.Details ?? tag.Details;
        var rawFamily = !string.IsNullOrWhiteSpace(details?.Family) ? details.Family : BaseName(tag.Name);
        var family = TitleCase(rawFamily);
        var paramSize = details?.ParameterSize?.Trim();
        var displayName = string.IsNullOrWhiteSpace(paramSize) ? family : $"{family} {paramSize}";

        return new ModelCard(
            Id: new ModelId(tag.Name),
            Provider: AiProvider.Ollama,
            Family: family,
            Name: displayName,
            Where: Where.Device,
            Can: MapCapabilities(show?.Capabilities, tag.Name, details?.Family, show?.Template),
            Tier: TierFromParameterSize(paramSize),
            Price: null,
            Bytes: bytes);
    }

    internal static Abilities MapCapabilities(string[]? capabilities)
        => MapCapabilities(capabilities, tagName: null, family: null, template: null);

    internal static Abilities MapCapabilities(string[]? capabilities, string? tagName, string? family, string? template)
    {
        if (IsEmbeddingTag(tagName, family))
        {
            return Abilities.Embed;
        }

        var abilities = Abilities.None;
        if (capabilities is not null)
        {
            foreach (var raw in capabilities)
            {
                abilities |= raw?.Trim().ToLowerInvariant() switch
                {
                    "completion" => Abilities.Text,
                    "tools" => Abilities.Tools,
                    "vision" => Abilities.Vision,
                    "thinking" => Abilities.Reasoning,
                    "embedding" => Abilities.Embed,
                    _ => Abilities.None,
                };
            }
        }

        if ((abilities & Abilities.Embed) == 0)
        {
            if ((abilities & Abilities.Tools) == 0 && SupportsToolsByTagOrTemplate(tagName, family, template)) { abilities |= Abilities.Tools; }
            if ((abilities & Abilities.Reasoning) == 0 && SupportsReasoningByTagOrFamily(tagName, family)) { abilities |= Abilities.Reasoning; }
        }

        return abilities == Abilities.None ? Abilities.Text : abilities;
    }

    private static bool IsEmbeddingTag(string? tagName, string? family)
        => ContainsAny(tagName, "embed", "bge-", "minilm", "paraphrase-multilingual") || ContainsAny(family, "embed", "bert");

    private static bool SupportsToolsByTagOrTemplate(string? tagName, string? family, string? template)
    {
        if (ContainsAny(template, ".Tools", "<tool_call>")) { return true; }
        return ContainsAny(tagName, "qwen3", "qwen2.5", "qwen2", "llama3.1", "llama3.2", "llama3.3", "llama4", "mistral", "mixtral", "devstral", "command-r", "deepseek", "gpt-oss", "hermes", "glm4", "functionary")
            || ContainsAny(family, "qwen3", "qwen2", "llama", "mistral", "deepseek", "glm4");
    }

    private static bool SupportsReasoningByTagOrFamily(string? tagName, string? family)
        => ContainsAny(tagName, "qwen3", "deepseek-r1", "qwq", "gpt-oss") || ContainsAny(family, "qwen3");

    private static bool ContainsAny(string? value, params string[] needles)
        => !string.IsNullOrWhiteSpace(value) && needles.Any(n => value.Contains(n, StringComparison.OrdinalIgnoreCase));

    internal static Tier TierFromParameterSize(string? parameterSize)
    {
        if (string.IsNullOrWhiteSpace(parameterSize))
        {
            return Tier.Balanced;
        }

        var text = parameterSize.Trim().ToUpperInvariant();
        var (multiplier, digits) = text.EndsWith('B')
            ? (1d, text[..^1])
            : text.EndsWith('M')
                ? (0.001d, text[..^1])
                : (0d, string.Empty);

        if (multiplier <= 0 || !double.TryParse(digits, NumberStyles.Float, CultureInfo.InvariantCulture, out var number) || number <= 0)
        {
            return Tier.Balanced;
        }

        var billions = number * multiplier;
        return billions < 8d ? Tier.Fast : billions < 30d ? Tier.Balanced : Tier.Deep;
    }

    private static string BaseName(string tagName)
    {
        var colon = tagName.IndexOf(':', StringComparison.Ordinal);
        return colon > 0 ? tagName[..colon] : tagName;
    }

    private static string TitleCase(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            return "Ollama";
        }

        var trimmed = value.Trim();
        return char.ToUpperInvariant(trimmed[0]) + trimmed[1..];
    }
}
