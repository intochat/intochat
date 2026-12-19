using System.Text.Json;

namespace IntoChat.OS.Modules.AI.Models;

internal static class ModelsDevJsonParser
{
    internal static Dictionary<string, ModelCard> Parse(string json)
    {
        var result = new Dictionary<string, ModelCard>(StringComparer.OrdinalIgnoreCase);
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
        {
            return result;
        }

        foreach (var providerProp in doc.RootElement.EnumerateObject())
        {
            if (!TryMapProvider(providerProp.Name, out var provider)
                || providerProp.Value.ValueKind != JsonValueKind.Object
                || !providerProp.Value.TryGetProperty("models", out var modelsEl)
                || modelsEl.ValueKind != JsonValueKind.Object)
            {
                continue;
            }

            foreach (var modelProp in modelsEl.EnumerateObject())
            {
                if (TryBuildCard(providerProp.Name, provider, modelProp.Name, modelProp.Value) is { } card)
                {
                    result[card.Id.Value] = card;
                }
            }
        }

        return result;
    }

    private static ModelCard? TryBuildCard(string providerKey, AiProvider provider, string fallbackName, JsonElement m)
    {
        if (m.ValueKind != JsonValueKind.Object) { return null; }

        var id = m.TryGetProperty("id", out var idEl) && idEl.ValueKind == JsonValueKind.String
            ? idEl.GetString() ?? fallbackName
            : fallbackName;
        if (string.IsNullOrWhiteSpace(id)) { return null; }

        var name = m.TryGetProperty("name", out var nameEl) && nameEl.ValueKind == JsonValueKind.String
            ? nameEl.GetString() ?? id
            : id;
        var abilities = ParseAbilities(m);
        var price = ParsePrice(m);
        var contextTokens = m.TryGetProperty("limit", out var limEl) && limEl.ValueKind == JsonValueKind.Object
            && limEl.TryGetProperty("context", out var ctxEl) && ctxEl.TryGetInt32(out var ctxVal) ? ctxVal : (int?)null;
        var tier = (abilities & Abilities.Reasoning) != 0 ? Tier.Deep
            : price is { InputPerMTok: > 0m and <= 0.50m } ? Tier.Fast : Tier.Balanced;

        return new ModelCard(new ModelId(id), provider, providerKey, name, Where.Cloud, abilities, tier, price, ContextWindowTokens: contextTokens);
    }

    private static Abilities ParseAbilities(JsonElement m)
    {
        var abilities = Abilities.Text;
        if (m.TryGetProperty("tool_call", out var tc) && tc.ValueKind == JsonValueKind.True) { abilities |= Abilities.Tools; }
        if (m.TryGetProperty("reasoning", out var rs) && rs.ValueKind == JsonValueKind.True) { abilities |= Abilities.Reasoning; }
        if (m.TryGetProperty("structured_output", out var so) && so.ValueKind == JsonValueKind.True) { abilities |= Abilities.StructuredOutput; }

        if (m.TryGetProperty("modalities", out var modEl) && modEl.ValueKind == JsonValueKind.Object)
        {
            abilities |= ParseModalities(modEl, "input", "image", Abilities.Vision, "audio", Abilities.Hear);
            abilities |= ParseModalities(modEl, "output", "audio", Abilities.Speak, "image", Abilities.Image);
        }

        return abilities;
    }

    private static Abilities ParseModalities(
        JsonElement modEl,
        string propName,
        string tokenA,
        Abilities flagA,
        string tokenB,
        Abilities flagB)
    {
        var flags = Abilities.None;
        if (!modEl.TryGetProperty(propName, out var arr) || arr.ValueKind != JsonValueKind.Array)
        {
            return flags;
        }

        foreach (var item in arr.EnumerateArray())
        {
            var s = item.GetString();
            if (string.Equals(s, tokenA, StringComparison.OrdinalIgnoreCase)) { flags |= flagA; }
            if (string.Equals(s, tokenB, StringComparison.OrdinalIgnoreCase)) { flags |= flagB; }
        }

        return flags;
    }

    private static ModelPrice? ParsePrice(JsonElement m)
    {
        if (!m.TryGetProperty("cost", out var costEl) || costEl.ValueKind != JsonValueKind.Object)
        {
            return null;
        }

        var input = ReadDecimal(costEl, "input");
        var output = ReadDecimal(costEl, "output");
        if (!input.HasValue && !output.HasValue)
        {
            return null;
        }

        return new ModelPrice(
            InputPerMTok: input ?? 0m,
            OutputPerMTok: output ?? 0m,
            CachedInputPerMTok: ReadDecimal(costEl, "cache_read"),
            ReasoningPerMTok: ReadDecimal(costEl, "reasoning"));
    }

    private static decimal? ReadDecimal(JsonElement obj, string prop)
        => obj.TryGetProperty(prop, out var el) && el.ValueKind == JsonValueKind.Number && el.TryGetDecimal(out var val)
            ? val
            : null;

    private static bool TryMapProvider(string key, out AiProvider provider)
    {
        switch (key.ToLowerInvariant())
        {
            case "openai": provider = AiProvider.OpenAI; return true;
            case "anthropic": provider = AiProvider.Anthropic; return true;
            case "google":
            case "google-vertex": provider = AiProvider.Google; return true;
            case "openrouter": provider = AiProvider.OpenRouter; return true;
            case "azure":
            case "azure-cognitive-services": provider = AiProvider.AzureFoundry; return true;
            default: provider = default; return false;
        }
    }
}
